// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Linq;
using System.Text;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Json=System.Collections.Generic.Dictionary<string,object>;
namespace MoonLink {
internal sealed class SunshineApi {
    readonly string root;
    readonly string auth;
    readonly byte[] certificate;
    readonly string ip;
    const string User="MoonLink";
    public SunshineApi(string address,string secret){
        // The Windows .NET 4 compiler otherwise defaults to pre-TLS 1.2 protocol selection.
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        ip=address;
        root="https://"+address+":"+(HostRuntime.Port+1);
        auth="Basic "+Convert.ToBase64String(Encoding.ASCII.GetBytes(User+":"+secret));
        var pem=File.ReadAllText(HostRuntime.Cert);
        var raw=Convert.FromBase64String(pem.Replace("-----BEGIN CERTIFICATE-----","").Replace("-----END CERTIFICATE-----","").Trim());
        using(var x=new X509Certificate2(raw))certificate=x.RawData;
    }
    bool Pin(object sender,X509Certificate cert,X509Chain chain,SslPolicyErrors errors){
        return cert!=null&&certificate.SequenceEqual(cert.GetRawCertData());
    }
    Json Request(string path,string method,object body=null,bool setup=false,string csrf=null){
        if(setup&&(path!="password"||ip!="127.0.0.1"))throw new InvalidOperationException("只能在本机初始化主机。");
        if(ip!="127.0.0.1"&&!HostRuntime.Bound(ip))throw new IOException("Tailscale 连接已断开。");
        var req=(HttpWebRequest)WebRequest.Create(root+"/api/"+path);
        req.Method=method;
        req.Proxy=null;req.AllowAutoRedirect=false;req.KeepAlive=true;
        req.ServerCertificateValidationCallback=Pin;
        req.ConnectionGroupName="MoonLink-"+HostRuntime.Port;
        // Submitting a PIN is synchronous in Sunshine: the host can wait up to
        // its 10-second ping timeout before reporting the controller's confirmation.
        bool confirming=path=="pin"&&method=="POST";
        req.Timeout=confirming?14000:setup?4500:2700;
        req.ReadWriteTimeout=confirming?14000:3000;
        req.UserAgent="MoonLink/0.6";
        req.Accept="application/json";
        if(!setup)req.Headers[HttpRequestHeader.Authorization]=auth;
        if(!String.IsNullOrWhiteSpace(csrf))req.Headers["X-CSRF-Token"]=csrf;
        if(body!=null){
            var bytes=Encoding.UTF8.GetBytes(Engine.Serializer().Serialize(body));
            req.ContentType="application/json";req.ContentLength=bytes.Length;
            req.ServicePoint.Expect100Continue=false;
            using(var stream=req.GetRequestStream())stream.Write(bytes,0,bytes.Length);
            Array.Clear(bytes,0,bytes.Length);
        }
        using(var response=(HttpWebResponse)req.GetResponse()){
            if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>1000000)throw new IOException("本机主机接口返回异常。");
            using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
                var data=Engine.Serializer().Deserialize<Json>(reader.ReadToEnd());
                if(data==null)throw new IOException("无法读取本机主机配置。");
                return data;
            }
        }
    }
    public void Initialize(string secret){
        if(ip!="127.0.0.1"||File.Exists(HostRuntime.UserFile))throw new IOException("已配置过的主机不允许重复初始化。");
        RequireOK(Request("password","POST",new{currentUsername="",currentPassword="",newUsername=User,newPassword=secret,confirmNewPassword=secret},true));
        if(!File.Exists(HostRuntime.UserFile))throw new IOException("无法保存本机主机的保护凭据。");
    }
    static void RequireOK(Json response){
        if(!response.ContainsKey("status")||!Object.Equals(response["status"],true))throw new IOException("操作未完成，请检查配对码或重新发起请求。");
    }
    static IEnumerable<Json> List(Json data,string key){
        object raw;
        if(!data.TryGetValue(key,out raw)||!(raw is IEnumerable))throw new IOException("无法读取主机设备列表。");
        return ((IEnumerable)raw).Cast<object>().OfType<Json>();
    }
    static string Name(Json p){
        var name=Engine.Get(p,"name").Trim();
        return name.Length<=96?name:name.Substring(0,96);
    }
    public Json[] Requests(){
        return List(Request("pin","GET"),"pairings").Select(p=>new Json{
            {"id",Engine.Get(p,"id")},{"address",Engine.Get(p,"address")},{"name",Name(p)}
        }).ToArray();
    }
    public Json[] Clients(){
        return List(Request("clients/list","GET"),"named_certs").Select(p=>new Json{
            {"id",Engine.Get(p,"uuid")},{"name",Name(p)},{"enabled",!String.Equals(Engine.Get(p,"enabled"),"false",StringComparison.OrdinalIgnoreCase)}
        }).ToArray();
    }
    void Write(string path,object data,bool delete=false){
        var csrf=Engine.Get(Request("csrf-token","GET"),"csrf_token");
        if(String.IsNullOrWhiteSpace(csrf))throw new IOException("本机授权会话失效，请重启月桥。");
        RequireOK(Request(path,delete?"DELETE":"POST",data,false,csrf));
    }
    public void Pair(string requestId,string pin,string name,bool decline){
        if(!Regex.IsMatch(requestId,@"\A[a-fA-F0-9]{32}\z"))throw new ArgumentException("无效的连接请求。");
        var r=Requests().FirstOrDefault(x=>Engine.Get(x,"id")==requestId);
        if(r==null)throw new IOException("请求已结束，请在控制端重新发起配对。");
        if(decline){Write("pin",new{pairing_id=requestId},true);return;}
        if(!Regex.IsMatch(pin,@"\A[0-9]{4}\z"))throw new ArgumentException("请输入控制端显示的四位配对码。");
        if(String.IsNullOrWhiteSpace(name)||name.Any(Char.IsControl)||Encoding.UTF8.GetByteCount(name)>128)throw new ArgumentException("请填写有效的设备名称。");
        Write("pin",new{pairing_id=requestId,pin=pin,name=name.Trim()});
    }
    public void Change(string uuid,bool remove,bool enabled){
        Guid value;
        if(!Guid.TryParse(uuid,out value)||!Clients().Any(x=>Engine.Get(x,"id")==uuid))throw new ArgumentException("授权记录已变更，请刷新。");
        if(remove)Write("clients/unpair",new{uuid=uuid});
        else Write("clients/update",new{uuid=uuid,enabled=enabled});
    }
}
}
