// SPDX-License-Identifier: GPL-3.0-only
// The UI receives public device information only. Private keys and automatic
// pairing data stay in local pipes and the authenticated peer transport.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;

namespace MoonLink {
internal sealed partial class Engine {
    internal Action<int,bool> NetworkPrompt=delegate{};
    readonly object networkGate=new object();
    NetworkService mesh;
    internal NetworkService Network{
        get{lock(networkGate){if(mesh==null)mesh=new NetworkService(this);return mesh;}}
    }
    internal bool MeshEnabled {get{return Network.Enabled;}}
    internal void CloseNetwork(){lock(networkGate){if(mesh!=null)mesh.Dispose();}}
    internal void ServiceChanged(bool serving){if(mesh!=null)mesh.Serving(serving);}
    internal object NetworkCommand(string command,Json msg){
        if(command=="meshSettings"){
            if(Active||Network.Busy||Sharing&&!Network.Personal)throw new InvalidOperationException("请先停止共享或当前连接。");
            Network.Configure(Get(msg,"profile"),Get(msg,"mode"));
            return Status();
        }
        if(command=="meshEndShare")return Host.EndShare(Get(msg,"sid"));
        if(command=="meshPause"||command=="meshResume")return Network.Pause(Get(msg,"peer"),command=="meshPause");
        return Network.Command(command,msg);
    }
}

internal sealed class NetworkService:IDisposable {
#if HOST_FIXTURE || TEST_WINDOW
    internal static readonly string Dir=Path.Combine(Engine.Root,"isolated-link");
#else
    internal static readonly string Dir=Path.Combine(Engine.Data,"Link");
#endif
    static readonly string Identity=Path.Combine(Dir,"identity.dat");
    static readonly string NetworkFile=Path.Combine(Dir,"network.txt");
    static readonly string PublicProfile=Path.Combine(Engine.Root,"MoonLink.network");
    static readonly string Grants=Path.Combine(Dir,"grants.dat");
    static readonly string Paused=Path.Combine(Dir,"paused.dat");
    static readonly Regex Key=new Regex(@"\A[a-f0-9]{64}\z");
    static readonly Regex Tag=new Regex(@"\A[a-f0-9]{32}\z");
    static readonly Regex ValidProfile=new Regex(@"\Amoonlink(?:\+https)?://[0-9.]{7,15}:[0-9]{1,5}#[A-Za-z0-9_-]{180,1420}\z");
    // Only a private build pins its own network. Nothing supplied by a hub,
    // a newly imported profile or the WebView can turn this mode on.
    static readonly string PersonalProfile=ReadPersonalProfile();
    static string ReadPersonalProfile(){
        using(var data=typeof(NetworkService).Assembly.GetManifestResourceStream("Personal.network")){
            if(data==null)return "";
            using(var r=new StreamReader(data,Encoding.UTF8)){
                var value=r.ReadToEnd().Trim();
                return ValidProfile.IsMatch(value)?value:"";
            }
        }
    }
    readonly Engine owner;
    readonly object gate=new object(),writeGate=new object();
    readonly Dictionary<string,string> permissions=new Dictionary<string,string>();
    HashSet<string> paused=new HashSet<string>();
    bool accessError,changing;
    string status="starting",device="",label="",address="",sid="",peer="",peerName="",route="",profile="";
    Json[] peers=new Json[0],waiting=new Json[0];
    bool isOwner,hosting,connected,receiving,approved,disposed;
    bool known;
    int rtt;
    Process child;
    long revision,videoBytes;
    public bool Enabled{get{lock(gate)return profile.Length>0;}}
    public bool Personal{get{lock(gate)return profile.Length>0&&profile==PersonalProfile;}}
    public bool Ready{get{lock(gate)return !changing&&status=="roster"&&child!=null;}}
    public bool Busy{get{lock(gate)return sid!="";}}
    public string IncomingId{get{lock(gate)return receiving?sid:"";}}
    static string ReadProfile(){
#if (HOST_FIXTURE && !TEST_MESH) || TEST_WINDOW
        return "";
#else
        var path=File.Exists(NetworkFile)?NetworkFile:PublicProfile;
        if(!File.Exists(path))return "";
        string v=File.ReadAllText(path,Encoding.UTF8).Trim();
        return v=="legacy"?"":v;
#endif
    }
    static byte[] Protect(byte[] bytes){return ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);}
    static byte[] Unprotect(byte[] bytes){return ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser);}
    static byte[] Seed(){
        Directory.CreateDirectory(Dir);
        if((File.GetAttributes(Dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("网络身份目录必须是本地文件夹。");
        if(!File.Exists(Identity)){
            var seed=new byte[32];
            try{
                using(var rng=RandomNumberGenerator.Create())rng.GetBytes(seed);
                var data=Protect(seed);
                using(var f=new FileStream(Identity,FileMode.CreateNew,FileAccess.Write,FileShare.None))f.Write(data,0,data.Length);
            }finally{Array.Clear(seed,0,seed.Length);}
        }
        var key=Unprotect(File.ReadAllBytes(Identity));
        if(key.Length!=32)throw new IOException("月桥设备身份不可用。");
        return key;
    }
    static string Read(Json e,string k){return Engine.Get(e,k);}
    static bool Yes(Json e,string k){return String.Equals(Read(e,k),"True",StringComparison.OrdinalIgnoreCase);}
    static Json[] List(Json e,string k){
        object data;
        if(!e.TryGetValue(k,out data)||!(data is IEnumerable))return new Json[0];
        return ((IEnumerable)data).Cast<object>().OfType<Json>().Where(v=>Key.IsMatch(Read(v,"id"))).Take(48).ToArray();
    }
    public NetworkService(Engine engine){
        owner=engine;
        try{
            profile=ReadProfile();
            if(File.Exists(Grants)){
                var file=Engine.Serializer().Deserialize<Dictionary<string,string>>(Encoding.UTF8.GetString(Unprotect(File.ReadAllBytes(Grants))));
                if(file==null)throw new InvalidDataException();
                foreach(var pair in file){
                    Guid u;
                    if(!Key.IsMatch(pair.Key)||!Guid.TryParse(pair.Value,out u))throw new InvalidDataException();
                    permissions[pair.Key]=pair.Value;
                }
            }
            if(File.Exists(Paused)){
                var ids=Engine.Serializer().Deserialize<string[]>(Encoding.UTF8.GetString(Unprotect(File.ReadAllBytes(Paused))));
                if(ids==null||ids.Any(id=>id==null||!Key.IsMatch(id)))throw new InvalidDataException();
                paused=new HashSet<string>(ids);
            }
        }catch(Exception){permissions.Clear();accessError=true;}
    }
    public void Configure(string value,string mode){
        string next=mode=="legacy"?"":value.Trim();
        if(mode=="bundled"&&File.Exists(PublicProfile))next=File.ReadAllText(PublicProfile).Trim();
        if(mode!="legacy"&&!ValidProfile.IsMatch(next))throw new ArgumentException("请粘贴完整的月桥网络配置，或使用随安装包提供的服务器。");
        Directory.CreateDirectory(Dir);
        lock(gate){
            if(Busy||changing||disposed||hosting&&!Personal)throw new InvalidOperationException("请先结束当前连接或共享。");
            if(next==profile)return;
            changing=true;
        }
        try{
            owner.Host.BeforeNetworkChange();
            lock(gate){
                if(Busy||hosting||disposed)throw new InvalidOperationException("网络正在切换，请稍后重试。");
                HostRuntime.AtomicWrite(NetworkFile,Encoding.UTF8.GetBytes(next==""?"legacy":next));
                var previous=child;child=null;
                if(previous!=null)ClosePipe(previous);
                profile=next;status="starting";isOwner=false;peers=waiting=new Json[0];device="";revision++;
            }
        }finally{lock(gate)changing=false;}
    }
    static void ClosePipe(Process p){
        try{p.StandardInput.Close();}catch(Exception){}
    }
    // For self-hosting: derive only the public identifier without joining a
    // network. Never send private key bytes through the UI or command line.
    string PublicId(){
        if(Key.IsMatch(device))return device;
        var exe=Path.Combine(Engine.Root,"MoonLinkNet.exe");
        var info=new ProcessStartInfo(exe){CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,
            RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,WorkingDirectory=Engine.Root};
        var key=Seed();
        try{
            using(var p=Process.Start(info)){
                var data=Encoding.UTF8.GetBytes(Engine.Serializer().Serialize(new{seed=Convert.ToBase64String(key),publicId=true})+"\n");
                try{p.StandardInput.BaseStream.Write(data,0,data.Length);}
                finally{Array.Clear(data,0,data.Length);ClosePipe(p);}
                if(!p.WaitForExit(5000)){p.Kill();throw new IOException("读取本机身份超时。");}
                string id=Engine.Serializer().Deserialize<string>(p.StandardOutput.ReadToEnd());
                if(id==null||!Key.IsMatch(id))throw new IOException("无法读取本机身份。");
                return id;
            }
        }finally{Array.Clear(key,0,key.Length);}
    }
    void WriteLocked(object data){
        if(child==null)throw new IOException("月桥网络尚未连接。");
        var s=Engine.Serializer().Serialize(data)+"\n";
        byte[] bytes=Encoding.UTF8.GetBytes(s);
        lock(writeGate){
            try{var pipe=child.StandardInput.BaseStream;pipe.Write(bytes,0,bytes.Length);pipe.Flush();}
            finally{Array.Clear(bytes,0,bytes.Length);}
        }
    }
    void Start(){
        if(child!=null||profile==""||disposed)return;
        if(!ValidProfile.IsMatch(profile)){status="config";return;}
        var exe=Path.Combine(Engine.Root,"MoonLinkNet.exe");
        if(!File.Exists(exe)){status="missing";return;}
        try{
            var info=new ProcessStartInfo(exe){CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,
                WorkingDirectory=Engine.Root};
            var key=Seed();
            try{
                var proc=new Process{StartInfo=info};
                if(!proc.Start())throw new IOException("无法启动网络组件。");
                proc.ErrorDataReceived+=delegate{};proc.BeginErrorReadLine();
                child=proc;
                Task.Run(()=>Pump(proc));
                label=Environment.MachineName;
#if TEST_MESH
                label=File.Exists(Path.Combine(Engine.Root,"side-a"))?"Test A":"Test B";
#endif
                WriteLocked(new{seed=Convert.ToBase64String(key),name=label,profile=profile});
            }finally{Array.Clear(key,0,key.Length);}
        }catch(Exception){status="key";if(child!=null)ClosePipe(child);}
    }
    public object Snapshot(){
        lock(gate){
            Start();
            string player=Engine.Player(),version="";
            if(player!=null)version=FileVersionInfo.GetVersionInfo(player).ProductVersion;
            var list=peers.Select(p=>new{id="ml-"+Read(p,"id"),key=Read(p,"id"),ip=Read(p,"ip"),name=Read(p,"name"),
                os="Windows",type="pc",mobile=false,mesh=true,online=Yes(p,"online"),serving=Yes(p,"ready"),
                paused=Personal&&(paused.Contains(Read(p,"id"))||Permission(Read(p,"id"))<0)}).ToArray();
            return new{mesh=true,personal=Personal,accessError=accessError,ready=Ready,installed=true,self=label.Length>0?label:Environment.MachineName,selfIp=device,
                isOwner=isOwner,meshState=status,waiting=waiting,engine=player!=null,enginePath=player,version=version,peers=list,
                bundled=player!=null,revision=revision,session=Session(),shipped=File.Exists(PublicProfile)};
        }
    }
    object Session(){
        return new{sid=sid,key=peer,name=peerName,host=receiving,approved=approved,connected=connected,known=known,route=route,rtt=rtt,videoBytes=videoBytes};
    }
    public void Serving(bool on){
        lock(gate){
            if(accessError)on=false;
            if(hosting==on)return;
            hosting=on;
            if(Ready)try{WriteLocked(new{kind="ready",ready=on});}catch(IOException){}
            if(!on&&receiving&&Busy)StopLocked();
        }
    }
    void Pump(Process proc){
        try{
            string row;
            while((row=proc.StandardOutput.ReadLine())!=null){
                if(row.Length>100000)continue;
                var data=Engine.Serializer().Deserialize<Json>(row);
                if(data==null)continue;
                OnEvent(proc,data);
            }
        }catch(Exception){}
        finally{
            bool interrupted=false;
            lock(gate){
                if(child==proc){child=null;interrupted=true;Clear();status="offline";peers=waiting=new Json[0];revision++;}
            }
            ClosePipe(proc);
            try{if(!proc.WaitForExit(2500))proc.Kill();}catch(Exception){}
            proc.Dispose();
            if(interrupted&&!disposed){
                owner.Notify(new{meshEvent=new{kind="offline"}});
                owner.Host.LostNetwork();
            }
        }
    }
    void Clear(){
        connected=approved=receiving=known=false;peer=peerName=sid=address=route="";rtt=0;videoBytes=0;
    }
    void StopLocked(){
        if(sid!=""&&child!=null)try{WriteLocked(new{kind="stop",sid=sid});}catch(IOException){}
        Clear();revision++;
        owner.NetworkPrompt(waiting.Length,false);
    }
    public void Stop(){lock(gate)StopLocked();}
    public bool StopIncoming(string session){
        lock(gate){
            if(!Personal||!receiving||!Busy||session!=sid)return false;
            hosting=false;
            if(Ready)try{WriteLocked(new{kind="ready",ready=false});}catch(IOException){}
            StopLocked();
            return true;
        }
    }
    int Permission(string id){
        string uuid;
        return permissions.TryGetValue(id,out uuid)?owner.Host.ClientPermission(uuid):0;
    }
    bool MemberOnline(string id){
        return Key.IsMatch(id)&&id!=device&&peers.Any(x=>Read(x,"id")==id&&Yes(x,"online"));
    }
    bool Blocked(string id){
        return accessError||(Personal&&paused.Contains(id))||Permission(id)<0;
    }
    public object Pause(string id,bool pause){
        string resume=null,end=null;
        lock(gate){
            if(!Personal||!Ready||accessError||!Key.IsMatch(id)||!peers.Any(p=>Read(p,"id")==id))
                throw new IOException("无法更新设备，请刷新网络列表。");
            if(!pause&&Permission(id)<0)resume=permissions[id];
            var next=new HashSet<string>(paused);
            if(pause)next.Add(id);else next.Remove(id);
            HostRuntime.AtomicWrite(Paused,Protect(Encoding.UTF8.GetBytes(Engine.Serializer().Serialize(next.ToArray()))));
            paused=next;revision++;
            if(pause&&receiving&&peer==id)end=sid;
        }
        // Never hold the mesh lock while stopping the encoder or calling its API.
        if(end!=null)owner.Host.EndShare(end);
        if(resume!=null)owner.Host.Change(resume,"enable");
        return Snapshot();
    }
    public void SyncRoute(string session){
        string path;
        int delay;
        lock(gate){
            if(!connected||receiving||session!=sid||!approved)return;
            path=route;delay=rtt;
        }
        owner.ReportRoute(session,path,delay);
    }
    public string TagFor(string host){
        lock(gate){
            if(!connected||receiving||host!=address||!approved||!Tag.IsMatch(sid))throw new IOException("设备通道已关闭，请重新连接。");
            return sid;
        }
    }
    public void PassCode(string tag,string pin){
        lock(gate){
            if(connected&&sid==tag&&!receiving&&!known&&Regex.IsMatch(pin,@"\A\d{4}\z"))WriteLocked(new{kind="pair",sid=tag,pin=pin});
        }
    }
    public bool CurrentGrant(string session,string other){
        lock(gate)return Ready&&hosting&&receiving&&connected&&approved&&!known&&session==sid&&peer==other
            &&MemberOnline(other)&&!Blocked(other);
    }
    public void SaveGrant(string session,string other,string uuid){
        Guid x;if(!Guid.TryParse(uuid,out x))return;
        lock(gate){
            if(!CurrentGrant(session,other))return;
            permissions[other]=uuid;
            HostRuntime.AtomicWrite(Grants,Protect(Encoding.UTF8.GetBytes(Engine.Serializer().Serialize(permissions))));
            known=true;
        }
    }
    public void RemoveGrant(string uuid){
        lock(gate){
            var keys=permissions.Where(x=>x.Value==uuid).Select(x=>x.Key).ToArray();
            foreach(var key in keys)permissions.Remove(key);
            if(keys.Length>0)HostRuntime.AtomicWrite(Grants,Protect(Encoding.UTF8.GetBytes(Engine.Serializer().Serialize(permissions))));
        }
    }

    void OnEvent(Process proc,Json data){
        string kind=Read(data,"kind"),id=Read(data,"id"),session=Read(data,"sid"),other=Read(data,"peer"),name=Read(data,"name");
        object payload=null;
        bool closeHost=false,readyNow=false;
        int joins;
        bool incoming;
        lock(gate){
            if(disposed||child!=proc)return;
            if(Key.IsMatch(id))device=id;
            switch(kind){
            case "roster":
                bool was=Ready;isOwner=Yes(data,"owner");peers=List(data,"peers");waiting=List(data,"waiting");
                status=kind;revision++;
                if(Busy&&!MemberOnline(peer))StopLocked();
                readyNow=!was;
                if(!was&&hosting)WriteLocked(new{kind="ready",ready=true});
                break;
            case "unregistered":case "pending":case "rejected":case "offline":case "duplicate":
                closeHost=Ready||hosting;
                status=kind;peers=waiting=new Json[0];isOwner=false;Clear();revision++;
                break;
            case "request":
                if(!Ready||!hosting||Busy||!Tag.IsMatch(session)||!MemberOnline(other)||Blocked(other)){
                    if(Tag.IsMatch(session))WriteLocked(new{kind="deny",sid=session,peer=other});
                    return;
                }
                sid=session;peer=other;peerName=name;receiving=true;approved=connected=false;
                // Membership in the pinned personal network grants desktop access.
                // The stream certificate still requires a real, session-bound
                // exchange over the authenticated tunnel on first use.
                known=Permission(peer)==1&&Yes(data,"known");
                if(known||Personal){approved=true;WriteLocked(new{kind="accept",sid=sid,peer=peer,known=known});kind="checking";}
                break;
            case "asking":
                if(!Key.IsMatch(other)||!Tag.IsMatch(session)||receiving)return;
                sid=session;peer=other;peerName=name;approved=true;break;
            case "checking":
                if(!Busy||session!=sid)return;break;
            case "up":
                if(!Busy||session!=sid||peer!=other||!approved)return;
                if(!Ready||!MemberOnline(other)||receiving&&(!hosting||Blocked(other))){StopLocked();return;}
                known=Yes(data,"known");connected=true;address=Read(data,"ip");route=Read(data,"route");
                break;
            case "path":
                if(!connected||session!=sid)return;
                route=Read(data,"route");Int32.TryParse(Read(data,"rtt"),out rtt);
                Int64.TryParse(Read(data,"videoBytes"),out videoBytes);
                break;
            case "pair":
                if(!CurrentGrant(session,other))return;
                string temporary=Read(data,"pin");
                if(!Regex.IsMatch(temporary,@"\A[0-9]{4}\z"))return;
                Task.Run(()=>owner.Host.ApproveLink(session,other,name,temporary));
                return;
            case "closed":case "denied":case "timeout":case "notReady":case "failed":case "busy":
                if(session.Length>0&&Busy&&sid!=session)return;
                if(peer.Length>0)other=peer;
                Clear();break;
            case "saveFailed":case "memberLimit":break;
            default:return;
            }
            if(kind!="path")revision++;
            joins=waiting.Length;incoming=receiving&&!approved;
            payload=new{kind=kind,sid=session,key=other,session=Session(),revision=revision};
        }
        owner.Notify(new{meshEvent=payload});
        if(kind=="path")SyncRoute(session);
        if(kind!="path")owner.NetworkPrompt(joins,incoming);
        if(closeHost)owner.Host.LostNetwork();
        if(readyNow)owner.Host.ResumeIfReady();
    }
    public object Command(string cmd,Json m){
        var id=Read(m,"peer");var action=Read(m,"action");var token=Read(m,"sid");
        lock(gate){
            if(cmd=="meshInfo")return Snapshot();
            if(cmd=="meshPublicId")return PublicId();
            if(cmd=="meshStop"){StopLocked();return true;}
            if(cmd=="meshJoin"&&(status=="rejected"||status=="unregistered"||status=="pending")){
                WriteLocked(new{kind="requestJoin"});return true;
            }
            if(!Ready)throw new IOException("未接入月桥网络，请在网络诊断里检查服务器状态。");
            if(!Key.IsMatch(id))throw new ArgumentException("请选择正确的月桥设备。");
            if(cmd=="meshMember"&&isOwner&&new[]{"memberAdd","memberReject","memberRemove"}.Contains(action)){
                if(action=="memberRemove"){
                    if(!peers.Any(p=>Read(p,"id")==id))throw new IOException("设备列表已变化，请刷新。");
                    if(peer==id)StopLocked();
                    string grant;
                    if(permissions.TryGetValue(id,out grant))RemoveGrant(grant);
                }else if(!waiting.Any(p=>Read(p,"id")==id))throw new IOException("加入申请已结束。");
                WriteLocked(new{kind=action,peer=id});return true;
            }
            if(cmd=="meshConnect"){
                if(Busy)throw new IOException("已有连接，请先断开。");
                var p=peers.FirstOrDefault(d=>Read(d,"id")==id);
                if(p==null||!Yes(p,"online"))throw new IOException("对方月桥离线。请打开电脑并运行月桥。");
                if(!Yes(p,"ready"))throw new IOException("设备在线，桌面尚未就绪。请稍候再试，或检查这台电脑的网络诊断。");
                string policy=Read(m,"policy");
                WriteLocked(new{kind="connect",peer=id,policy=policy=="https"||policy=="relay"?policy:"auto",known=Yes(m,"known")});
                return true;
            }
            if(cmd=="meshReply"&&!Personal&&hosting&&receiving&&!approved&&peer==id&&sid==token&&Tag.IsMatch(token)){
                approved=action=="accept";
                WriteLocked(new{kind=approved?"accept":"deny",sid=sid,peer=id,known=false});return true;
            }
            throw new IOException("申请已失效，请重新发起。");
        }
    }
    public void Dispose(){
        lock(gate){
            disposed=true;
            StopLocked();
            if(child!=null)ClosePipe(child);
        }
    }
}
}
