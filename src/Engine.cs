using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace MoonLink {
internal sealed partial class Engine {
    internal static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    internal static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonLink");
    static readonly string ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    static readonly string Ts = Path.Combine(ProgramFiles, "Tailscale", "tailscale.exe");
    static readonly Regex HostLabel = new Regex(@"\A[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\z");
    internal static JavaScriptSerializer Serializer() { return new JavaScriptSerializer {MaxJsonLength=8*1024*1024}; }
    internal static string Get(Json o, string k) {
        object v; return o!=null && o.TryGetValue(k,out v) && v!=null ? v.ToString() : "";
    }
    static bool Flag(Json o,string k) { object v; return o.TryGetValue(k,out v) && v is bool && (bool)v; }
    static string Allowed(Json o,string k,params string[] allowed) {
        string v = Get(o,k);
        if (!allowed.Contains(v)) throw new ArgumentException("串流参数无效，请恢复默认设置。");
        return v;
    }
    static bool IsApp(string a) {
        return a.Length>0 && a.Length<=160 && !a.StartsWith("-") && !a.EndsWith("\\") &&
            !a.Contains("\"") && !a.Any(c=>char.IsControl(c)) && a.Trim().Length>0;
    }
    internal static string StreamArgs(string host, string app, Json s) {
        host=ValidateHost(host);
        if (!IsApp(app)) throw new ArgumentException("应用名称包含不支持的字符。");
        string start="stream "+host+" \""+app+"\"";
        if(Flag(s,"inherit"))return start;
        string res=Get(s,"res");
        var m=Regex.Match(res,@"\A([0-9]{3,4})x([0-9]{3,4})\z");
        if(!m.Success || m.Groups.Cast<Group>().Skip(1).Any(g=>int.Parse(g.Value)<256||int.Parse(g.Value)>8192))
            throw new ArgumentException("自定义分辨率的宽、高请分别设为 256 到 8192。");
        int fps,packet;
        if(!int.TryParse(Get(s,"fps"),out fps)||fps<10||fps>9999)throw new ArgumentException("帧率超出范围。");
        if(!int.TryParse(Get(s,"packet"),out packet)||(packet!=0&&(packet<1024||packet>65507)))throw new ArgumentException("包大小超出范围。");
        string decoder=Allowed(s,"decoder","auto","hardware","software");
        string sound=Allowed(s,"sound","stereo","5.1-surround","7.1-surround");
        string capture=Allowed(s,"capture","never","fullscreen","always");
        string mouse=Allowed(s,"mouse","smart","absolute","relative");
        bool absolute=mouse=="absolute"||(mouse=="smart"&&app.Equals("Desktop",StringComparison.OrdinalIgnoreCase));
        string screen = Allowed(s,"display","borderless","fullscreen","windowed");
        string codec = Allowed(s,"codec","auto","H.264","HEVC","AV1");
        decimal mbps;
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        if (!decimal.TryParse(Convert.ToString(s["rate"],culture),System.Globalization.NumberStyles.AllowDecimalPoint,culture,out mbps)
            ||mbps<0.5m||mbps>500m||mbps%0.5m!=0) throw new ArgumentException("请设置 0.5 至 500 Mbps 的码率，每档 0.5 Mbps。");
        int kbps=(int)(mbps*1000m);
        var args=new StringBuilder(start);
        args.Append(" --resolution "+res+" --fps "+fps+" --bitrate "+kbps+
            " --video-codec "+codec+" --display-mode "+screen+" --video-decoder "+decoder+
            " --audio-config "+sound+" --capture-system-keys "+capture);
        if(packet!=0)args.Append(" --packet-size "+packet);
        var toggles=new Dictionary<string,bool>{
            {"hdr",Flag(s,"hdr")},{"performance-overlay",Flag(s,"stats")},{"audio-on-host",Flag(s,"audio")},
            {"absolute-mouse",absolute},{"vsync",Flag(s,"vsync")},{"frame-pacing",Flag(s,"vsync")&&Flag(s,"pacing")},
            {"multi-controller",!Flag(s,"singlePad")},{"quit-after",Flag(s,"quitAfter")},
            {"mouse-buttons-swap",Flag(s,"swapMouse")},{"touchscreen-trackpad",Flag(s,"trackpad")},
            {"game-optimization",Flag(s,"optimize")},{"mute-on-focus-loss",Flag(s,"muteBlur")},
            {"background-gamepad",Flag(s,"bgPad")},{"reverse-scroll-direction",Flag(s,"reverse")},
            {"swap-gamepad-buttons",Flag(s,"swapPad")},{"keep-awake",Flag(s,"awake")},{"yuv444",Flag(s,"yuv")}
        };
        foreach(var item in toggles)args.Append((item.Value?" --":" --no-")+item.Key);
        return args.ToString();
    }
    static readonly Dictionary<string,string> Systems=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        {"windows","Windows"},{"linux","Linux"},{"macOS","macOS"},{"darwin","macOS"},{"iOS","iOS"},{"android","Android"}};
    internal object Status(){
        if(MeshEnabled)return Network.Snapshot();
        var peers=new List<object>(); string player=Player(),self=Environment.MachineName,err="";
        bool ready=false;string selfIp="";
        if(!File.Exists(Ts)) err="未找到 Tailscale，请先安装 Windows 客户端。";
        else try {
            var data=Read(Ts,"status --json",7500);
            var root=Serializer().Deserialize<Json>(data.Text);
            ready=Get(root,"BackendState")=="Running";
            if(!ready)err="Tailscale 未连接，请登录并连接网络。";
            else {
                var me = root["Self"] as Json;
                selfIp=LocalIp(me);
                if(!String.IsNullOrEmpty(Get(me,"HostName")))self=Get(me,"HostName");
                var table=root["Peer"] as Json;
                if(table!=null)foreach (var item in table.Values) {
                    var d=item as Json;
                    if(d==null||!d.ContainsKey("TailscaleIPs")||d["TailscaleIPs"]==null)continue;
                    string ip=((IEnumerable)d["TailscaleIPs"]).Cast<object>().Select(x=>x.ToString()).FirstOrDefault(x=>x.StartsWith("100.")&&!x.Contains(":"));
                    if(ip==null)continue;
                    string os=Get(d,"OS"),label,n=Get(d,"HostName"),id=Get(d,"ID");
                    if(!Systems.TryGetValue(os,out label))label=os.Length>0?os:"其他设备";
                    bool mobile=label=="iOS"||label=="Android";
                    peers.Add(new{id="ts-"+(id.Length>0?id:ip),ip=ip,os=label,name=n.Length>0?n:ip,online=Flag(d,"Online"),mobile=mobile,
                        type=n.ToLowerInvariant().Contains("laptop")||n.ToLowerInvariant().Contains("book")?"laptop":"pc"});
                }
            }
        } catch(Exception) {err="未能读取 Tailscale 状态，请确认服务已运行。";ready=false;peers.Clear();}
        string version="";
        if(player!=null)try{version=FileVersionInfo.GetVersionInfo(player).ProductVersion;}catch(IOException){}
        return new {ready=ready,self=self,selfIp=selfIp,installed=File.Exists(Ts),error=err,engine=player!=null,enginePath=player,version=version,peers=peers,
            shipped=File.Exists(Path.Combine(Root,"MoonLink.network")),bundled=player!=null};
    }
    static bool CheckService(string host) {
        try{
            var req=(HttpWebRequest)WebRequest.Create("http://"+ValidateHost(host)+(host.Contains(":")?"":":47989")+"/serverinfo");
            req.Proxy=null; req.AllowAutoRedirect=false; req.Timeout=3200; req.ReadWriteTimeout=2200; req.KeepAlive=false;
            using(var resp=req.GetResponse())
            using(var xml=XmlReader.Create(resp.GetResponseStream(),new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=65536})) {
                xml.MoveToContent(); if(xml.LocalName!="root")return false;
                while(xml.Read())if(xml.NodeType==XmlNodeType.Element&&(xml.LocalName=="appversion"||xml.LocalName=="GfeVersion"||xml.LocalName=="uniqueid"))return true;
            }
        }catch(Exception){}
        return false;
    }
    internal static string[] Route(string lines) {
        var route="未检测到路径";var ms="";
        foreach(string line in lines.Split('\n')){
            var match=Regex.Match(line,@"\bvia\s+(.+?)\s+in\s+([\d.]+)(ms|µs|us|s)\b",RegexOptions.IgnoreCase);
            if(!match.Success)continue;
            var via=match.Groups[1].Value;
            if(via.StartsWith("DERP",StringComparison.OrdinalIgnoreCase))route="DERP 中继";
            else if(via.IndexOf("peer",StringComparison.OrdinalIgnoreCase)>=0)route="节点中继";
            else if(Regex.IsMatch(via,@"^(?:\d+\.\d+\.\d+\.\d+|\[[0-9a-fA-F:%.]+\]):\d+$"))route="P2P 直连";
            else route="路径未知";
            ms=match.Groups[2].Value+" "+match.Groups[3].Value;
        }
        return new[]{route,ms};
    }
    static object Ping(string host) {
        string address=host;
        var service=Task.Run(()=>CheckService(address));host=HostOnly(address);
        var result=new[]{"非 Tailscale 地址",""};
        if(File.Exists(Ts)&&(!Regex.IsMatch(host,@"^[\d.]+$")||Regex.IsMatch(host,@"^100\.(6[4-9]|[7-9]\d|1[01]\d|12[0-7])\."))){
            try{result=Route(Read(Ts,"ping --c 3 --timeout 2s "+host,10000).Text);}
            catch(Exception){result=new[]{"路径检测超时",""};}
        }
        return new{route=result[0],ms=result[1],service=service.Wait(5500)&&service.Result?"服务可达":"服务未响应"};
    }
    internal static byte[] WakePayload(string raw) {
        if(!Regex.IsMatch(raw,@"\A(?:[0-9a-fA-F]{2}[:-]){5}[0-9a-fA-F]{2}\z"))throw new ArgumentException("请填写有效的网卡 MAC 地址。");
        var mac=raw.Split(':','-').Select(s=>Convert.ToByte(s,16)).ToArray();
        if(mac.All(x=>x==0)||(mac[0]&1)!=0)throw new ArgumentException("请使用主机网卡的单播 MAC 地址。");
        var payload=new byte[102];
        for(int i=0;i<6;i++)payload[i]=0xff;
        for(int i=0;i<16;i++)Array.Copy(mac,0,payload,6+i*6,6);
        return payload;
    }
    static object LocalWake(string mac) {
        var bytes=WakePayload(mac);
        using(var socket=new System.Net.Sockets.UdpClient()){
            socket.EnableBroadcast=true;
            socket.Send(bytes,bytes.Length,new IPEndPoint(IPAddress.Broadcast,9));
        }
        return true;
    }
    static string Cover(string uri,string player,string id,ref int remaining){
        try{
            Uri u; if(!Uri.TryCreate(uri,UriKind.Absolute,out u)||!u.IsFile||u.IsUnc||!String.IsNullOrEmpty(u.Host))return "";
            var path=Path.GetFullPath(u.LocalPath);
            var dir=Path.GetDirectoryName(path);
            Guid uuid;
            if(!Guid.TryParse(Path.GetFileName(dir),out uuid)||Path.GetFileName(path)!=id+".png")return "";
            var root=Path.GetDirectoryName(dir);
            var portable=Path.Combine(Path.GetDirectoryName(player),"boxart");
            var installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Moonlight Game Streaming Project","Moonlight","cache","boxart");
            if(!String.Equals(root,portable,StringComparison.OrdinalIgnoreCase)&&!String.Equals(root,installed,StringComparison.OrdinalIgnoreCase))return "";
            if(!File.Exists(path)||new FileInfo(path).Length>Math.Min(remaining,768000))return "";
            if(new[]{path,dir,root}.Any(x=>(File.GetAttributes(x)&FileAttributes.ReparsePoint)!=0))return "";
            byte[] png=File.ReadAllBytes(path); if(png.Length<8||png[0]!=137||png[1]!=80||png[2]!=78||png[3]!=71)return "";
            remaining-=png.Length;
            return "data:image/png;base64,"+Convert.ToBase64String(png);
        }catch(Exception){return "";}
    }
    internal static object[] Apps(string csv,string player){
        int remaining=3000000;
        var items=new List<object>();
        var pattern=new Regex("^\"(.+)\",([0-9]+),(true|false),(true|false),(true|false),(true|false),\"([^\"]*)\"$");
        foreach(var row in csv.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
            var m=pattern.Match(row);
            if(m.Success&&IsApp(m.Groups[1].Value)) {
                var cover=Cover(m.Groups[7].Value,player,m.Groups[2].Value,ref remaining);
                items.Add(new{name=m.Groups[1].Value,cover=cover,hdr=m.Groups[3].Value=="true",id=m.Groups[2].Value,hidden=m.Groups[5].Value=="true",direct=m.Groups[6].Value=="true"});
            }
            if(items.Count>=500)break;
        }
        return items.ToArray();
    }
    internal object Handle(Json msg) {
        string cmd=Get(msg,"cmd");
        if(cmd=="status")return Status();
        if(cmd.StartsWith("mesh",StringComparison.Ordinal))return NetworkCommand(cmd,msg);
        if(cmd.StartsWith("host",StringComparison.Ordinal))return HostCommand(cmd,msg);
        if(cmd=="preferences")return Preferences.Read();
        if(cmd=="savePrefs")return Preferences.Save(msg["prefs"] as Json,msg["before"] as Json);
        if(cmd=="wake")return LocalWake(Get(msg,"mac"));
        if(cmd=="ping")return Ping(ValidateHost(Get(msg,"host")));
        if(cmd=="stop")return Stop();
        var player=Player();
        if(player==null)throw new InvalidOperationException("月桥串流内核缺失，请完整解压 Windows 版压缩包。");
        if(new[]{"library","hardware","discover","wakeSaved","forget","rename","pads","map","unmap","appPref"}.Contains(cmd))
            return Request(player,cmd,msg);
        var host=ValidateHost(Get(msg,"host"));
        if(cmd=="apps"){
            var output=Read(player,"list "+host+" --csv",40000);
            if(output.Code!=0)throw new InvalidOperationException("无法读取应用列表。请检查设备是否在线，重新连接后再试。");
            return Apps(output.Text,player);
        }
        string args;
        if(cmd=="pair")args="pair "+host;
        else if(cmd=="quit")args="quit "+host;
        else if(cmd=="stream")args=StreamArgs(host,Get(msg,"app"),msg["settings"] as Json);
        else throw new ArgumentException("未知请求。");
        return Launch(cmd,player,args,msg);
    }
}
}
