// Local process bridge for MoonLink's embedded player.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;

namespace MoonLink {
internal sealed partial class Engine {
    internal static string ValidateHost(string h) {
        if(h==null||h.Length==0||h.Length>260||!Regex.IsMatch(h,@"\A[a-zA-Z0-9.\-:\[\]]+\z"))
            throw new ArgumentException("请填写主机地址。");
        string name=h,port="";
        var m=Regex.Match(h,@"^\[([0-9a-fA-F:.]+)\](?::([0-9]{1,5}))?$");
        if(m.Success){name=m.Groups[1].Value;port=m.Groups[2].Value;}
        else if(h.Count(c=>c==':')==1){
            name=h.Split(':')[0];port=h.Split(':')[1];
            if(!Regex.IsMatch(port,@"^[0-9]{1,5}$"))throw new ArgumentException("端口无效。");
        }
        if(port.Length>0&& (int.Parse(port)<1||int.Parse(port)>65535))throw new ArgumentException("端口应为 1 到 65535。");
        IPAddress ip;
        bool addr=IPAddress.TryParse(name,out ip);
        if(addr&&ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetworkV6)
            return "["+ip.ToString()+"]:"+(port.Length==0?"47989":int.Parse(port).ToString());
        if(!m.Success&&name.Length<=253&&((addr&&ip.ToString()==name)||(!Regex.IsMatch(name,@"^[\d.]+$")&&name.Split('.').All(p=>HostLabel.IsMatch(p)))))
            return name+(port.Length==0?"":":"+int.Parse(port).ToString());
        throw new ArgumentException("请填写有效的 IPv4、IPv6 或 DNS 名称，可附端口。");
    }
    static string HostOnly(string h){
        return h.StartsWith("[") ? h.Substring(1,h.IndexOf(']')-1) : h.Split(':')[0];
    }
    internal static string Player() {
        var path=Path.Combine(Root,"Moonlight","MoonLinkCore.exe");
        return File.Exists(path)&&File.Exists(Path.Combine(Root,"Moonlight","portable.dat"))?path:null;
    }
    static ProcessStartInfo Info(string file,string args) {
        return new ProcessStartInfo(file,args) {
            WorkingDirectory=Path.GetDirectoryName(file),UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardError=true,RedirectStandardOutput=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
    }
    class Output { public int Code; public string Text; }
    static Output Read(string file,string args,int ms,Dictionary<string,string> vars=null) {
        using (var proc = new Process {StartInfo=Info(file,args)}) {
            if(vars!=null)foreach(var pair in vars)proc.StartInfo.EnvironmentVariables[pair.Key]=pair.Value;
            if(file!=Ts){
                proc.StartInfo.RedirectStandardInput=true;
                proc.StartInfo.EnvironmentVariables["MOONLINK_CONTROL"]="1";
            }
            if(!proc.Start())throw new InvalidOperationException("无法启动本地程序。");
            var stdout=proc.StandardOutput.ReadToEndAsync(); var stderr=proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(ms)) {
                if(file!=Ts)SendStop(proc);
                throw new TimeoutException("设备响应超时，请检查网络与主机是否在线。");
            }
            if (!Task.WaitAll(new Task[]{stdout,stderr},2000)) throw new TimeoutException("读取引擎结果超时。");
            return new Output {Code=proc.ExitCode,Text=stdout.Result};
        }
    }
    static Json DecodeEvent(string text){
        if(String.IsNullOrEmpty(text)||!text.StartsWith("{")||text.Length>4000000)return null;
        try{return Serializer().Deserialize<Json>(text);}catch(ArgumentException){}catch(InvalidOperationException){}
        return null;
    }
    static Json Request(string player,string verb,Json msg){
        var vars=new Dictionary<string,string>();
        var uuid=Get(msg,"uuid");
        if(verb=="rename"||verb=="forget"||verb=="wakeSaved"||verb=="appPref"){
            if(!Regex.IsMatch(uuid,@"\A[A-Za-z0-9{}._-]{1,100}\z"))throw new ArgumentException("主机标识无效，请重新发现设备。");
            vars["MOONLINK_HOST_ID"]=uuid;
            if(verb=="wakeSaved")verb="wake";
            if(verb=="rename"){
                var name=Get(msg,"name").Trim();
                if(name.Length<1||name.Length>64||name.Any(char.IsControl))throw new ArgumentException("请填写有效的名称。");
                vars["MOONLINK_NAME"]=name;
            }
            if(verb=="appPref"){
                int id;
                if(!int.TryParse(Get(msg,"appId"),out id)||id<1)throw new ArgumentException("应用编号无效。");
                vars["MOONLINK_APP_ID"]=id.ToString();
                vars["MOONLINK_APP_ACTION"]=Allowed(msg,"op","hide","show","direct","clear");
            }
        }
        if(verb=="map"||verb=="unmap"){
            string id=Get(msg,"guid"),mapping=Get(msg,"mapping");
            if(!Regex.IsMatch(id,@"\A[0-9a-fA-F]{32}\z"))throw new ArgumentException("无法识别手柄。");
            if(verb=="map"&&!Regex.IsMatch(mapping,@"\A[0-9a-z:~+.,-]{1,1600}\z"))throw new ArgumentException("请至少映射一个按键。");
            vars["MOONLINK_PAD"]=id;vars["MOONLINK_MAPPING"]=mapping;
        }
        var result=Read(player,verb,verb=="discover"?24000:verb=="hardware"?35000:12000,vars);
        var data=result.Text.Split('\n').Select(row=>DecodeEvent(row.Trim())).LastOrDefault(x=>x!=null);
        if(result.Code!=0||data==null||Get(data,"event")=="error"){
            var why=Get(data,"message");
            throw new InvalidOperationException(why.Length>0?why:"未收到引擎响应，请检查安装文件。");
        }
        return data;
    }

    readonly object gate=new object();
    Process active;
    string activeStream="";
    bool streaming;
#if TEST_MESH
    internal volatile string WindowReady="";
#endif
    internal Action StreamStateChanged=delegate{};
    internal bool Streaming {get{lock(gate)return streaming;}}
    internal bool DisconnectStream(){
        lock(gate)return streaming&&Stop();
    }
    internal void ReportRoute(string session,string path,int rtt){
        if(session.Length==0||(path!="direct"&&path!="p2p"&&path!="turn"&&path!="https"))return;
        lock(gate){
            if(active==null||requestedStop||activeStream!=session)return;
            try{
                active.StandardInput.WriteLine("link "+path+" "+Math.Max(0,Math.Min(9999,rtt)));
                active.StandardInput.Flush();
            }catch(IOException){}catch(InvalidOperationException){}
        }
    }
    bool requestedStop=false;
    internal Action<object> Notify=delegate{};
    internal bool Active {get{lock(gate)return active!=null;}}
    static void SendStop(Process child){
        try{child.StandardInput.WriteLine("stop");child.StandardInput.Flush();}catch(IOException){}catch(InvalidOperationException){}
    }
    internal bool Stop(){
        lock(gate){
            if(active==null)return false;
            if(requestedStop)return true;
            requestedStop=true;
            SendStop(active);
            return true;
        }
    }
    object Launch(string cmd,string player,string args,Json msg){
        var info=Info(player,args);
        info.RedirectStandardInput=true;
        var env=info.EnvironmentVariables;
        env["MOONLINK_CONTROL"]="1";
        env.Remove("MOONLINK_REQUEST_TAG");
        string tag="",stream="";
        if(Flag(msg,"mesh")&&(cmd=="stream"||cmd=="pair")){
            var current=Network.TagFor(ValidateHost(Get(msg,"host")));
            if(cmd=="pair")env["MOONLINK_REQUEST_TAG"]=tag=current;
            else stream=current;
        }
        env.Remove("MOONLINK_REPLACE_APP");
        int value;
        if(int.TryParse(Get(msg,"cx"),out value))env["MOONLINK_X"]=value.ToString();
        if(int.TryParse(Get(msg,"cy"),out value))env["MOONLINK_Y"]=value.ToString();
        var replace=Get(msg,"replace");
        if(cmd=="stream"&&replace.Length>0&&IsApp(replace))env["MOONLINK_REPLACE_APP"]=replace;
        var process=new Process{StartInfo=info};
        string request=Get(msg,"request");
        lock(gate){
            if(active!=null)throw new InvalidOperationException("请先结束正在进行的连接。");
            if(!process.Start())throw new InvalidOperationException("无法启动月桥串流内核。");
            requestedStop=false;
            active=process;
            activeStream=stream;
            streaming=cmd=="stream";
#if TEST_MESH
            if(streaming)WindowReady="";
#endif
        }
        if(cmd=="stream")StreamStateChanged();
        Task.Run(()=>Pump(process,cmd,request,tag));
        if(stream!="")Network.SyncRoute(stream);
        return new {started=true};
    }
    void Pump(Process process,string cmd,string request,string tag){
        int code=-1;bool stopped=false;
        try{
#if TEST_MESH
            var pairWatch=Stopwatch.StartNew();
            process.ErrorDataReceived+=(sender,e)=>{
                if(cmd=="pair"&&e.Data!=null){
                    var part=Regex.Match(e.Data,@"Failed pairing at stage #[1-5]|Incorrect PIN|Server likely already pairing");
                    if(part.Success)Console.Error.WriteLine("Pairing status: "+part.Value);
                }
                if(cmd!="stream"||e.Data==null)return;
                var trace=Regex.Match(e.Data,@"MoonLink window ready: (present|timeout) after [0-9]+ ms");
                if(trace.Success){
                    WindowReady=trace.Groups[1].Value;
                    Console.Error.WriteLine(trace.Value);
                }
            };
#else
            process.ErrorDataReceived+=delegate{};
#endif
            process.BeginErrorReadLine();
            string row;
            while((row=process.StandardOutput.ReadLine())!=null){
                var data=DecodeEvent(row);
#if TEST_MESH
                if(Get(data,"event")=="route")Console.Error.WriteLine("Core route "+Get(data,"message"));
                if(cmd=="pair"&&(Get(data,"event")=="failed"||Get(data,"event")=="error")){
                    var reason=Get(data,"message").ToLowerInvariant();
                    Console.Error.WriteLine("Pairing failed after "+pairWatch.ElapsedMilliseconds+" ms: "+
                        (reason.Contains("timed out")||reason.Contains("超时")||reason.Contains("timeout")?"timeout":
                        reason.Contains("pin")?"code rejected":reason.Contains("cancel")?"cancelled":"unspecified"));
                }
#endif
                if(tag!=""&&Get(data,"event")=="pin"){
                    Network.PassCode(tag,Get(data,"pin"));
                    data=new Json{{"event","approving"}};
                }
                if(data!=null&&Get(data,"event").Length>0)Notify(new{engineEvent=data,cmd=cmd,request=request});
            }
            process.WaitForExit();
            code=process.ExitCode;
        }catch(Exception){SendStop(process);}
        finally{
            lock(gate){
                if(active==process){stopped=requestedStop;active=null;activeStream="";requestedStop=false;streaming=false;}
            }
            if(cmd=="stream")StreamStateChanged();
            process.Dispose();
            Notify(new {engineEvent=new Dictionary<string,object>{{"event","ended"},{"code",code},{"cancelled",stopped||code==4}},cmd=cmd,request=request});
        }
    }
}
}
