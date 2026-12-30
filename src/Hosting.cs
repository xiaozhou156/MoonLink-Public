// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;
namespace MoonLink {
internal sealed partial class Engine {
    HostService host;
    internal Action<bool,bool,int> ShowHostState=delegate{};
    readonly object hostGate=new object();
    internal HostService Host{
        get{lock(hostGate){if(host==null)host=new HostService(this);return host;}}
    }
    internal bool Sharing {get {lock(hostGate){ return host!=null&&host.Busy;}}}
    internal void ShutDownHost(){ HostService h;lock(hostGate){h=host;}if(h!=null)h.Shutdown(); }
    internal static string LocalIp(Json me){
        object ips;
        if(me==null||!me.TryGetValue("TailscaleIPs",out ips)||!(ips is IEnumerable))return "";
        return ((IEnumerable)ips).Cast<object>().Select(x=>x.ToString()).FirstOrDefault(x=>x.StartsWith("100.")&&!x.Contains(":"))??"";
    }
    internal static string HostingAddress(){
#if HOST_FIXTURE
        return "127.0.0.1";
#else
        if(!File.Exists(Ts))throw new IOException("请先安装 Tailscale。");
        string ip="";
        try{
            var root=Serializer().Deserialize<Json>(Read(Ts,"status --json",5000).Text);
            if(Get(root,"BackendState")=="Running")ip=LocalIp(root["Self"] as Json);
        }catch(Exception){throw new IOException("无法读取 Tailscale，已暂停共享。");}
        if(ip.Length==0||!HostRuntime.Bound(ip))throw new IOException("请先连接 Tailscale，再开启本机被控。");
        return ip;
#endif
    }
    object HostCommand(string cmd,Json msg){
        if(cmd=="hostInfo")return Host.Snapshot();
        if(Network.Personal&&cmd!="hostPolicy"){
            if(cmd=="hostApply")return Host.ApplyPreferences(Flag(msg,"input"),Flag(msg,"sound"),Flag(msg,"extras"));
            throw new InvalidOperationException("请在网络诊断中管理自己的设备。");
        }
        if(cmd=="hostPolicy"||cmd=="hostStart"){
            var input=Flag(msg,"input");var sound=Flag(msg,"sound");var extras=Flag(msg,"extras");
            if(cmd=="hostPolicy")return Host.InitializePolicy(input,sound,extras);
            return Host.Enable(input,sound,extras);
        }
        if(cmd=="hostStop")return Host.Disable();
        if(cmd=="hostPair"||cmd=="hostDecline")return Host.Reply(Get(msg,"id"),Get(msg,"pin"),Get(msg,"name"),cmd=="hostDecline");
        if(cmd=="hostChange")return Host.Change(Get(msg,"id"),Allowed(msg,"action","enable","disable","remove"));

        throw new ArgumentException("未知的本机请求。");
    }
}
internal sealed class HostService {
    readonly Engine owner;
    readonly object gate=new object();
    readonly object apiGate=new object();
    readonly ManualResetEvent stop=new ManualResetEvent(false);
    readonly AutoResetEvent refresh=new AutoResetEvent(false);
    HostJob process;
    SunshineApi api;
    Task worker;
    string stage="off",detail="",ip="",last="";
    bool allowInput,allowSound,allowExtras,closing,independent;
    // Local intent and the lifetime of the encoder are different. Only an
    // authenticated roster makes a mesh device eligible to start listening.
    readonly object policyGate=new object();
    static readonly string PolicyPath=Path.Combine(NetworkService.Dir,"hosting.txt");
    volatile bool policyLoaded,wanted;
    bool pendingStart,requestedInput,requestedSound,requestedExtras;
    long revision;
    string previous="";
    DateTime began=DateTime.MinValue;
    Json[] requests=new Json[0],clients=new Json[0];
    public HostService(Engine engine){owner=engine;}
    public bool Busy{get{lock(gate)return stage=="starting"||stage=="on"||stage=="stopping";}}
    void Preferences(bool input,bool sound,bool extras){
        requestedInput=input;requestedSound=sound;requestedExtras=input&&extras;
    }
    void SavePolicy(bool value){
        Directory.CreateDirectory(NetworkService.Dir);
        if((File.GetAttributes(NetworkService.Dir)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("无法保存本机被控设置，请检查月桥数据目录。");
        HostRuntime.AtomicWrite(PolicyPath,System.Text.Encoding.ASCII.GetBytes(value?"on":"off"));
    }
    public object InitializePolicy(bool input,bool sound,bool extras){
        if(owner==null||!owner.MeshEnabled)return Snapshot();
        lock(policyGate){
            if(!policyLoaded){
                Preferences(input,sound,extras);
                // A personal build follows the app lifetime on its pinned network.
                // Keep the separate on/off preference for other networks intact.
                if(owner.Network.Personal)wanted=true;
                else try{
                    Directory.CreateDirectory(NetworkService.Dir);
                    if((File.GetAttributes(NetworkService.Dir)&FileAttributes.ReparsePoint)!=0)throw new IOException();
                    wanted=File.ReadAllText(PolicyPath).Trim()=="on";
                }catch(FileNotFoundException){wanted=true;}
                catch(IOException){wanted=false;}
                catch(UnauthorizedAccessException){wanted=false;}
                policyLoaded=true;pendingStart=wanted;
            }
            else if(!Busy)Preferences(input,sound,extras);
            ResumeIfReady();
            return Snapshot();
        }
    }
    public void BeforeNetworkChange(){
        Task old;
        lock(policyGate){
            pendingStart=wanted=policyLoaded=false;
            lock(gate){old=worker;if(Busy)Stop();}
        }
        if(old!=null&&!old.Wait(6000))throw new IOException("正在退出旧网络，请稍后重试。");
    }
    public object ApplyPreferences(bool input,bool sound,bool extras){
        lock(policyGate){
            if(!owner.Network.Personal||owner.Network.Busy||owner.Active)throw new IOException("请在当前连接结束后修改。");
            Preferences(input,sound,extras);
            wanted=policyLoaded=pendingStart=true;
            if(Busy)Stop();
            ResumeIfReady();
            return Snapshot();
        }
    }
    public bool EndShare(string session){
        lock(policyGate){
            if(!owner.Network.StopIncoming(session))return false;
            // Drop this tunnel and the encoder immediately. Keep the existing
            // device identity, access list and preference for future sessions.
            pendingStart=wanted;
            Stop();
            ResumeIfReady();
            return true;
        }
    }
    public object Enable(bool input,bool sound,bool extras){
        if(owner==null||!owner.MeshEnabled)return Start(input,sound,extras);
        lock(policyGate){
            SavePolicy(true);
            Preferences(input,sound,extras);
            wanted=policyLoaded=pendingStart=true;
            ResumeIfReady();
            return Snapshot();
        }
    }
    public object Disable(){
        if(owner==null||!owner.MeshEnabled)return Stop();
        lock(policyGate){
            wanted=pendingStart=false;policyLoaded=true;
            Stop();
            try{SavePolicy(false);}
            catch(Exception ex){
                if(!(ex is IOException||ex is UnauthorizedAccessException))throw;
                owner.Notify(new{hostWarning="本次已停止被控，但无法保存关闭设置。请检查本机数据目录。"});
            }
            Publish();
            return Snapshot();
        }
    }
    public void LostNetwork(){
        lock(policyGate){
            if(!policyLoaded)return;
            pendingStart=wanted;
            if(Busy)Stop();
        }
    }
    public void ResumeIfReady(){
        lock(policyGate){
            if(!pendingStart||!wanted||owner==null||!owner.MeshEnabled||!owner.Network.Ready)return;
            lock(gate){if(closing||stage=="stopping")return;}
            pendingStart=false;
            if(Busy)return;
            try{Start(requestedInput,requestedSound,requestedExtras);}
            catch(IOException){pendingStart=true;return;}
            Publish();
        }
    }
    object View(long change,bool active){
        return new{stage=stage,detail=detail,ip=ip,port=HostRuntime.Port,
              wanted=policyLoaded&&wanted,
              active=active,requests=requests,clients=clients,input=allowInput,sound=allowSound,extras=allowExtras,
              started=stage=="on"?began.ToString("HH:mm"):"",version=HostRuntime.HostVersion,change=change};
    }
    public object Snapshot(){
        lock(gate){
            bool active=stage=="on"&&process!=null&&process.Connected;
            var value=Engine.Serializer().Serialize(View(0,active));
            if(previous!=value){previous=value;revision++;}
            return View(revision,active);
        }
    }
    void Publish(){
        var snapshot=Snapshot();string data=Engine.Serializer().Serialize(snapshot);
        lock(gate){if(last==data)return;last=data;}
        if(owner!=null){
            bool on;
            lock(gate){on=stage=="on";owner.ShowHostState(on,process!=null&&process.Connected,requests.Length);}
            if(independent)owner.ServiceChanged(on);
            owner.Notify(new{hostStatus=snapshot});
        }
    }
    void Info(string value){lock(gate){if(!stop.WaitOne(0))detail=value;}Publish();}
    public object Start(bool input,bool sound,bool extras=false){
        bool mesh=owner!=null&&owner.MeshEnabled;
        if(mesh&&!owner.Network.Ready)throw new IOException("请先加入月桥网络。");
        lock(gate){
            if(closing)throw new IOException("月桥正在退出。");
            if(Busy)return Snapshot();
            stage="starting";ip="";detail="正在检查本机网络…";
            allowInput=input;allowSound=sound;allowExtras=input&&extras;independent=mesh;
            requests=new Json[0];clients=new Json[0];stop.Reset();
            worker=Task.Factory.StartNew(Run,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
            return Snapshot();
        }
    }
    public object Stop(){
        lock(gate){
            if(!Busy){stage="off";detail="";return Snapshot();}
            stage="stopping";detail="正在结束共享…";
            requests=new Json[0];stop.Set();
            // User-initiated disconnects must not queue behind a pending PIN exchange.
            if(process!=null)process.RequestStop();
            return Snapshot();
        }
    }
    public void Shutdown(){
        Task w;
        lock(gate){closing=true;w=worker;stop.Set();if(process!=null)process.RequestStop();}
        if(w!=null)try{w.Wait(6000);}catch(AggregateException){}
    }
    void Check(){
        if(stop.WaitOne(0))throw new OperationCanceledException();
    }
    static void CheckOtherHosts(){
        foreach(string name in new[]{"sunshine","Apollo"})
            foreach(var p in Process.GetProcessesByName(name))using(p){
                if(!p.HasExited)throw new IOException("检测到正在运行的 Sunshine 或 Apollo。请先退出该服务，再重试。月桥不会修改其他服务。");
            }
    }
    void EndJob(){
        HostJob child;
        lock(apiGate){api=null;}
        lock(gate){child=process;process=null;}
        if(child!=null)child.Dispose();
    }
    void Launch(string address,string secret,bool init){
        Check();HostRuntime.CheckAvailable(address);
        HostRuntime.Configure(address,!init&&allowInput,!init&&allowSound,!init&&allowExtras);
        Check();
        var child=new HostJob(HostRuntime.Base,()=>refresh.Set());
        lock(gate)process=child;
        var watch=Stopwatch.StartNew();
        Exception failure=null;
        while(watch.ElapsedMilliseconds<52000){
            Check();
            if(!child.Running)throw new IOException("内置串流服务已退出。请检查显示器、显卡驱动和端口占用。");
            if(child.NoEncoder)throw new IOException("找不到可用的显示器或编码器，请确认已登录 Windows 且显示器可用。");
            if(File.Exists(HostRuntime.Cert)){
                try{
                    var next=new SunshineApi(address,secret);
                    if(init&&!File.Exists(HostRuntime.UserFile))next.Initialize(secret);
                    var paired=next.Clients();
                    var pending=next.Requests();
                    lock(apiGate)api=next;
                    lock(gate){requests=independent?new Json[0]:pending;clients=paired;}
                    return;
                }catch(WebException ex){
                    failure=ex;
                    using(var response=ex.Response as HttpWebResponse){
                        if(response!=null&&(response.StatusCode==HttpStatusCode.Unauthorized||response.StatusCode==HttpStatusCode.Forbidden))
                            throw new IOException("本机身份未通过验证，已停止共享。请使用创建身份的 Windows 账号。");
                    }
                }catch(FormatException ex){failure=ex;}
            }
            stop.WaitOne(250);
        }
        throw new IOException(failure==null?"主机启动超时。请检查显卡驱动和本机端口。":"无法验证本机串流服务，请检查网络和本机证书。");
    }
    static string Describe(Exception ex){
        if(ex is UnauthorizedAccessException)return "无法访问月桥的本机数据目录，请检查当前 Windows 用户权限。";
        if(ex is WebException)return "本机串流服务暂时没有响应，请稍后重试。";
        if(ex is IOException||ex is ArgumentException)return ex.Message;
        return "本机桌面未就绪，请检查显示器、显卡驱动和所需的运行库。";
    }
    void Run(){
        string reason="";
        Mutex instance=null;
        bool owned=false;
        try{
            Check();
            instance=new Mutex(false,@"Local\MoonLink.DesktopHost.04");
            try{owned=instance.WaitOne(0);}catch(AbandonedMutexException){owned=true;}
            if(!owned)throw new IOException("另一个月桥窗口正在共享桌面，请先退出那个窗口。");
            CheckOtherHosts();
            var address=independent?"127.0.0.1":Engine.HostingAddress();
            Check();
            Info("正在准备内置串流组件…");
            HostRuntime.Prepare();
            Check();
            var secret=HostRuntime.Secret();
            if(!File.Exists(HostRuntime.UserFile)){
                Info("正在本机创建独立的配对身份，首次启动需要一点时间…");
                Launch("127.0.0.1",secret,true);
                Check();
                EndJob();
            }
            Check();
            Info("正在检测显示器和视频编码器…");
            Launch(address,secret,false);
            Check();
            if(independent?!owner.Network.Ready:!HostRuntime.Bound(address))throw new IOException("设备网络已断开，已停止共享。");
            lock(gate){
                Check();ip=address;stage="on";detail="";began=DateTime.Now;
            }
            Publish();
            var signals=new WaitHandle[]{stop,refresh};
            var network=Stopwatch.StartNew();
            int poll=0,errors=0;
            for(;;){
                int result=WaitHandle.WaitAny(signals,850);
                if(result==0)break;
                // Show or dismiss the local indicator before the slower API poll.
                if(result==1)Publish();
                if(!process.Running)throw new IOException("内置串流服务已退出，请检查显示器后重试。");
                if(independent?!owner.Network.Ready:!HostRuntime.Bound(address))throw new IOException("设备网络已断开，已停止共享。");
                if(!independent&&network.ElapsedMilliseconds>=12000){
                    if(Engine.HostingAddress()!=address)throw new IOException("Tailscale 地址已改变，请重新开启被控。");
                    network.Restart();
                }
                try{
                    lock(apiGate){
                        Check();
                        var pending=independent?new Json[0]:api.Requests();
                        var paired=(result==1||poll++%5==0)?api.Clients():null;
                        lock(gate){
                            Check();requests=pending;if(paired!=null)clients=paired;
                        }
                    }
                    errors=0;
                }catch(WebException e){
                    if(e.Response!=null)e.Response.Close();
                    if(++errors>=3)throw new IOException("本机串流服务无响应，已停止共享。");
                }
                Publish();
            }
        }catch(OperationCanceledException){}
        catch(Exception ex){if(!stop.WaitOne(0))reason=Describe(ex);}
        finally{
            EndJob();
            if(instance!=null){if(owned)instance.ReleaseMutex();instance.Dispose();}
            lock(gate){
                ip="";detail=reason;stage=reason.Length==0?"off":"error";
                requests=new Json[0];clients=new Json[0];
            }
            Publish();
            // The network may have recovered while the old encoder was stopping.
            ResumeIfReady();
        }
    }
    void Ready(){
        lock(gate)if(stage!="on"||api==null||stop.WaitOne(0))throw new IOException("请等本机桌面就绪后再试。");
    }
    public object Reply(string id,string pin,string name,bool decline){
        if(independent)throw new IOException("请使用月桥的设备授权。");
        lock(apiGate){
            Ready();
            try{
                api.Pair(id,pin,name,decline);
                lock(gate)requests=requests.Where(x=>Engine.Get(x,"id")!=id).ToArray();
            }catch(WebException e){
                if(e.Response!=null)e.Response.Close();
                if(stop.WaitOne(0))throw new IOException("本机被控已关闭。");
                if(e.Status==WebExceptionStatus.Timeout)throw new IOException("等待配对结果超时，请查看已授权设备后再决定是否重试。");
                throw new IOException("配对未完成，请核对 PIN 或重新发起请求。");
            }finally{refresh.Set();}
        }
        Publish();
        return Snapshot();
    }
    public object Change(string id,string action){
        bool revoke=independent&&action!="enable";
        bool disconnect;
        lock(gate)disconnect=action!="enable"&&process!=null&&process.Connected;
        if(revoke)owner.Network.Stop();
        lock(apiGate){
            Ready();
            try{
                disconnect|=action!="enable"&&process!=null&&process.Connected;
                api.Change(id,action=="remove",action=="enable");
                var paired=api.Clients();
                lock(gate){
                    clients=paired;
                    // The upstream API does not map an active stream to a particular certificate.
                    disconnect|=action!="enable"&&process!=null&&process.Connected;
                    if(disconnect)Stop();
                }
            }catch(WebException e){
                if(e.Response!=null)e.Response.Close();
                throw new IOException("授权列表更新失败，请刷新重试。");
            }finally{refresh.Set();}
        }
        // The confirmation for an active stream promises to stop hosting.
        // Persist that decision without acquiring policyGate inside apiGate.
        if(disconnect&&revoke)Disable();
        if(independent&&action=="remove")owner.Network.RemoveGrant(id);
        Publish();
        return Snapshot();
    }
    internal int ClientPermission(string uuid){
        lock(gate){
            var match=clients.FirstOrDefault(v=>Engine.Get(v,"id")==uuid);
            if(match==null)return 0;
            return Object.Equals(match["enabled"],true)?1:-1;
        }
    }
    internal void ApproveLink(string tag,string other,string name,string pin){
        if(!independent||owner==null)return;
#if TEST_MESH
        Console.Error.WriteLine("Host authorization received");
        var elapsed=Stopwatch.StartNew();
        bool traced=false;
#endif
        try{
            var timer=Stopwatch.StartNew();
            while(timer.ElapsedMilliseconds<12000&&!stop.WaitOne(0)){
                if(!owner.Network.CurrentGrant(tag,other))return;
                lock(apiGate){
                    Ready();
                    var all=api.Requests();
                    var pending=all.Where(x=>Engine.Get(x,"name")=="MoonLink-"+tag&&Engine.Get(x,"address")=="127.0.0.1").ToArray();
#if TEST_MESH
                    if(!traced&&all.Length>0){
                        traced=true;
                        Console.Error.WriteLine("Pending request match "+pending.Length+" tag="+(Engine.Get(all[0],"name")=="MoonLink-"+tag)+" length="+Engine.Get(all[0],"name").Length+" local="+(Engine.Get(all[0],"address")=="127.0.0.1"));
                    }
#endif
                    if(pending.Length==1&&owner.Network.CurrentGrant(tag,other)){
                        var previous=new HashSet<string>(api.Clients().Select(x=>Engine.Get(x,"id")));
                        if(String.IsNullOrWhiteSpace(name)||name.Any(Char.IsControl))name="月桥设备";
                        if(name.Length>26)name=name.Substring(0,26);
                        string display=name+" · "+other.Substring(0,8);
                        api.Pair(Engine.Get(pending[0],"id"),pin,display,false);
                        var current=api.Clients();
                        var added=current.Where(x=>!previous.Contains(Engine.Get(x,"id"))&&Engine.Get(x,"name")==display).ToArray();
                        if(added.Length==1)owner.Network.SaveGrant(tag,other,Engine.Get(added[0],"id"));
                        lock(gate)clients=current;
                        refresh.Set();
                        return;
                    }
                }
                stop.WaitOne(125);
            }
        }catch(Exception ex){
#if TEST_MESH
            // Only the stage and exception type. Never write codes, keys or API payloads.
            Console.Error.WriteLine("Host authorization error "+ex.GetType().Name+" at "+(ex.TargetSite==null?"unknown":ex.TargetSite.Name)+" after "+elapsed.ElapsedMilliseconds+"ms");
#endif
            if(ex is WebException&&((WebException)ex).Response!=null)((WebException)ex).Response.Close();
        }
        if(owner.Network.CurrentGrant(tag,other)){
            owner.Notify(new{meshEvent=new{kind="pairFailed",sid=tag,key=other}});
            owner.Network.Stop();
        }
    }
}
}
