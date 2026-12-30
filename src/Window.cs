using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Json=System.Collections.Generic.Dictionary<string,object>;

[assembly:AssemblyTitle("月桥远程")]
[assembly:AssemblyProduct("MoonLink")]
[assembly:AssemblyVersion("0.6.0.0")]

namespace MoonLink {
internal sealed partial class Window : Form {
    const string Origin="https://moonlink.invalid/";
    static readonly Assembly This=typeof(Window).Assembly;
    readonly WebView2 web = new WebView2();
    readonly Engine engine = new Engine();
    readonly int edge;
    readonly NotifyIcon hostTray=new NotifyIcon();
    readonly ToolStripMenuItem disconnectStream=new ToolStripMenuItem("断开当前串流");
    readonly ToolStripMenuItem disableHost=new ToolStripMenuItem("关闭本机被控");
    ShareNotice notice;
    int requestCount;
    int networkJoins;
    bool networkIncoming,hostEnabled;
    bool exitApproved;
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);

    [STAThread]
    public static void Main() {
        try{SetProcessDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using(var window=new Window()){
            try{Application.Run(window);}
            finally{
                window.engine.Stop();
                window.engine.ShutDownHost();
                window.engine.CloseNetwork();
                window.hostTray.Dispose();
                if(window.notice!=null)window.notice.Dispose();
            }
        }
    }
    Window(){
        Text="月桥远程 · MoonLink"; Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.None;
        BackColor=Color.FromArgb(231,235,243);
        var bounds=Screen.FromPoint(Cursor.Position).WorkingArea;
        double scale;
        using(var g=Graphics.FromHwnd(IntPtr.Zero)){scale=g.DpiX/96.0;}
        edge=Math.Max(3,(int)(scale*3));
        MinimumSize=new Size(Math.Min(bounds.Width,(int)(810*scale)),Math.Min(bounds.Height,(int)(555*scale)));
        Size=new Size(Math.Min(bounds.Width,(int)(1220*scale)+edge*2),Math.Min(bounds.Height,(int)(762*scale)+edge*2));
        Padding=new Padding(edge);
        web.Dock=DockStyle.Fill;
        web.DefaultBackgroundColor=Color.FromArgb(245,247,251);
        Controls.Add(web);
        Shown+=Begin;
        hostTray.Icon=Icon;
        hostTray.Text="月桥远程";
        hostTray.DoubleClick+=(s,e)=>ShowHost();
        hostTray.BalloonTipClicked+=(s,e)=>ShowHost();
        var menu=new ContextMenuStrip();
        disconnectStream.Visible=false;
        disconnectStream.Click+=(s,e)=>engine.DisconnectStream();
        menu.Items.Add(disconnectStream);
        menu.Items.Add("打开月桥",null,(s,e)=>ShowHost());
        disableHost.Enabled=false;
        disableHost.Click+=(s,e)=>EndCurrentShare();
        menu.Items.Add(disableHost);
        hostTray.ContextMenuStrip=menu;
        engine.StreamStateChanged=()=>{
            if(IsDisposed||!IsHandleCreated)return;
            try{BeginInvoke(new Action(RefreshTray));}catch(InvalidOperationException){}
        };
        engine.NetworkPrompt=(joins,incoming)=>{
            if(IsDisposed||!IsHandleCreated)return;
            try{BeginInvoke(new Action(()=>NetworkNotice(joins,incoming)));}catch(InvalidOperationException){}
        };
        engine.ShowHostState=(enabled,active,count)=>{
            if(IsDisposed||!IsHandleCreated)return;
            try{BeginInvoke(new Action(()=>UpdateNotice(enabled,active,count)));}catch(InvalidOperationException){}
        };
        FormClosing+=(sender,e)=>{
            if(e.CloseReason==CloseReason.UserClosing&&!exitApproved&&(engine.Active||engine.Sharing||engine.Network.Busy)&&web.CoreWebView2!=null){
                e.Cancel=true;
                web.CoreWebView2.PostWebMessageAsJson("{\"confirmClose\":true}");
            }else engine.Stop();
        };
        engine.Notify=data=>{
            if(IsDisposed||!IsHandleCreated)return;
            try{
                BeginInvoke(new Action(()=>{
                    if(!IsDisposed&&!web.IsDisposed&&web.CoreWebView2!=null&&web.CoreWebView2.Source==Origin)
                        web.CoreWebView2.PostWebMessageAsJson(Engine.Serializer().Serialize(data));
                }));
            }catch(InvalidOperationException){}
        };
        Resize+=(s,e)=>{
            Padding=new Padding(WindowState==FormWindowState.Maximized?0:edge);
            if(WindowState!=FormWindowState.Minimized&&lastState!=WindowState)ReportWindowState();
        };
    }
    void ShowHost(){
        if(IsDisposed||web.IsDisposed||web.CoreWebView2==null)return;
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Show();Activate();
        if(web.CoreWebView2.Source==Origin)web.CoreWebView2.PostWebMessageAsJson("{\"showHost\":true}");
    }
    void EndCurrentShare(){
        if(engine.Network.Personal)engine.Host.EndShare(engine.Network.IncomingId);
        else engine.Host.Disable();
    }
    void RefreshTray(){
        if(IsDisposed||Disposing)return;
        var playing=engine.Streaming;
        disconnectStream.Visible=playing;
        bool personal=engine.Network.Personal;
        disableHost.Visible=!personal||notice!=null;
        disableHost.Text=personal?"断开当前共享":"关闭本机被控";
        disableHost.Enabled=hostEnabled;
        hostTray.Visible=playing||hostEnabled||networkJoins>0;
        hostTray.Text="月桥远程 · "+(playing?"正在串流，右键可断开":notice!=null?"正在共享桌面":
            networkIncoming||requestCount>0?"收到连接请求":networkJoins>0?"新设备申请加入":personal?"我的设备":hostEnabled?"被控已开启":"本机被控");
    }
    void NetworkNotice(int joins,bool incoming){
        if(IsDisposed||Disposing)return;
        bool showJoin=joins>networkJoins,newRequest=incoming&&!networkIncoming;
        networkJoins=joins;networkIncoming=incoming;
        RefreshTray();
        if(!hostTray.Visible||ContainsFocus&&WindowState!=FormWindowState.Minimized)return;
#if !TEST_MESH
        if(newRequest)hostTray.ShowBalloonTip(10000,"月桥收到连接请求","点击核对设备身份，再决定是否允许访问桌面。",ToolTipIcon.Info);
        else if(showJoin)hostTray.ShowBalloonTip(10000,"有设备申请加入月桥",engine.Network.Personal?
            "请核对设备 ID。添加后，两台电脑可互相操作桌面。":"点击核对设备名称和 ID。加入网络后仍需单独授权访问桌面。",ToolTipIcon.Info);
#endif
    }
    void UpdateNotice(bool enabled,bool active,int count){
        if(IsDisposed||Disposing)return;
        hostEnabled=enabled;
        RefreshTray();
        if(enabled&&count>requestCount&&(!ContainsFocus||WindowState==FormWindowState.Minimized))
            hostTray.ShowBalloonTip(10000,"月桥收到连接请求","点击查看对方设备，确认是否允许连接。",ToolTipIcon.Info);
        requestCount=count;
        if(enabled&&active){
            if(notice==null||notice.IsDisposed){
                notice=new ShareNotice(this,EndCurrentShare,ShowHost,engine.Network.Personal);
                notice.Show();
            }
        }else if(notice!=null){
            notice.Dispose();notice=null;
        }
        RefreshTray();
    }
    protected override void WndProc(ref Message m) {
        base.WndProc(ref m);
        if(m.Msg==0x84&&m.Result==(IntPtr)1&&WindowState==FormWindowState.Normal){
            Point p=PointToClient(Cursor.Position);
            int x=p.X<edge?0:p.X>=Width-edge?2:1, y=p.Y<edge?0:p.Y>=Height-edge?2:1;
            int[] hits={13,12,14,10,1,11,16,15,17};
            m.Result=(IntPtr)hits[x+y*3];
        }
    }
    async void Begin(object sender,EventArgs e){
        try{
            try{
                var mode=Engine.Get(Preferences.Read(),"uidisplaymode");
                if(mode=="1")WindowAction("max");
                if(mode=="2"){MaximizedBounds=Screen.FromControl(this).Bounds;WindowState=FormWindowState.Maximized;}
            }catch(Exception){}
            int round=2;
            DwmSetWindowAttribute(Handle,33,ref round,sizeof(int));
#if TEST_WINDOW || TEST_HOST_WINDOW
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Engine.Root,"UITest"));
#else
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Engine.Data,"UI"));
#endif
            await web.EnsureCoreWebView2Async(env);
            var v=web.CoreWebView2;
            v.Settings.AreDevToolsEnabled=false;
            v.Settings.AreDefaultContextMenusEnabled=false;
            v.Settings.AreBrowserAcceleratorKeysEnabled=false;
            v.Settings.AreHostObjectsAllowed=false;
            v.Settings.IsZoomControlEnabled=false;
            v.Settings.IsStatusBarEnabled=false;
            v.Settings.IsPinchZoomEnabled=false;
            web.AllowExternalDrop=false;
            v.NewWindowRequested+=(o,a)=>a.Handled=true;
            v.PermissionRequested+=(o,a)=>a.State=CoreWebView2PermissionState.Deny;
            v.NavigationStarting+=(o,a)=>a.Cancel=a.Uri!=Origin;
            v.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            v.WebResourceRequested+=(o,a)=>{
                bool page=a.Request.Uri==Origin, art=a.Request.Uri==Origin+"lake.png";
                if(page||art){
                    var stream=This.GetManifestResourceStream(page?"index.html":"lake.png");
                    a.Response=env.CreateWebResourceResponse(stream,200,"OK","Content-Type: "+(page?"text/html; charset=utf-8":"image/png")+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
                }else a.Response=env.CreateWebResourceResponse(null,404,"Not found","");
            };
            v.WebMessageReceived+=Receive;
#if TEST_WINDOW || TEST_HOST_WINDOW
            await v.AddScriptToExecuteOnDocumentCreatedAsync("window.__noAutoDiscovery=true");
#endif
            v.Navigate(Origin);
#if TEST_WINDOW
            await VerifyWindow(v);
#elif TEST_HOST_WINDOW
            await VerifyLocalHostWindow(v);
#endif
        }catch(Exception ex){
#if TEST_HOST_WINDOW
            Console.Error.WriteLine("UI test failed: "+ex.Message);
            exitApproved=true;
            Environment.ExitCode=1;
#elif TEST_WINDOW
            File.WriteAllText(Path.Combine(Engine.Root,"error.txt"),ex.ToString());
#else
            MessageBox.Show("无法打开界面，请检查 Microsoft Edge WebView2 Runtime。\n"+ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
#endif
            Close();
        }
    }
    FormWindowState lastState=FormWindowState.Normal;
    void ReportWindowState(){
        lastState=WindowState;
        if(IsDisposed||web.IsDisposed||web.CoreWebView2==null||web.CoreWebView2.Source!=Origin)return;
        web.CoreWebView2.PostWebMessageAsJson(Engine.Serializer().Serialize(new{maximized=WindowState==FormWindowState.Maximized}));
    }
    void WindowAction(string op){
        if(op=="state"){ReportWindowState();return;}
        if(op=="dark"||op=="light"){
            bool dark=op=="dark";
            BackColor=dark?Color.FromArgb(56,57,60):Color.FromArgb(231,235,243);
            web.DefaultBackgroundColor=dark?Color.FromArgb(32,33,36):Color.FromArgb(245,247,251);
        }
        if(op=="exitApproved"){exitApproved=true;Close();return;}
        if(op=="exit")Close();
        if(op=="min")WindowState=FormWindowState.Minimized;
        if(op=="max"){
            var scr=Screen.FromControl(this);
            var a=scr.WorkingArea;
            MaximizedBounds=new Rectangle(a.X-scr.Bounds.X,a.Y-scr.Bounds.Y,a.Width,a.Height);
            WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;
        }
        if(op=="drag"&&WindowState==FormWindowState.Normal){
            ReleaseCapture();SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);
        }
    }
    async void Receive(object sender, CoreWebView2WebMessageReceivedEventArgs e){
        if(e.Source!=Origin||web.CoreWebView2.Source!=Origin)return;
        int key=0;object result=null;string error=null;
        try{
            var raw=e.WebMessageAsJson;
            if(raw.Length>8192)return;
            var msg=Engine.Serializer().Deserialize<Json>(raw);
            key=Convert.ToInt32(msg["key"]);
            var cmd=Engine.Get(msg,"cmd");
            if(cmd=="window"){WindowAction(Engine.Get(msg,"op"));return;}
            if(cmd=="stream"){
                var screen=Screen.FromControl(this);
                msg["cx"]=screen.Bounds.Left+screen.Bounds.Width/2;
                msg["cy"]=screen.Bounds.Top+screen.Bounds.Height/2;
            }
#if TEST_HOST_WINDOW && !TEST_MESH
            if(cmd=="status")result=LocalPeer();
            else
#endif
            result=await Task.Run(()=>engine.Handle(msg));
        }catch(Exception ex){error=ex.Message;}
        if(IsDisposed||web.IsDisposed||web.CoreWebView2==null||web.CoreWebView2.Source!=Origin)return;
        web.CoreWebView2.PostWebMessageAsJson(Engine.Serializer().Serialize(new {key=key,result=result,error=error}));
    }
#if TEST_WINDOW
    static async Task WaitFor(CoreWebView2 v,string condition){
        for(int i=0;i<120;i++){
            await Task.Delay(150);
            if(await v.ExecuteScriptAsync("!!("+condition+")")=="true")return;
        }
        throw new Exception("Window test timeout: "+condition);
    }
    async Task VerifyWindow(CoreWebView2 v){
        await WaitFor(v,"document.querySelector('#summary') && !busy");
        var status=await v.ExecuteScriptAsync("({native,ready:net.ready,engine:net.engine,visible:hosts.length,peers:net.peers.length,online:hosts.filter(x=>x.online).length,overflow:document.body.scrollWidth>innerWidth})");
        File.WriteAllText(Path.Combine(Engine.Root,"status-test.json"),status);
        int port;
        if(int.TryParse(Environment.GetEnvironmentVariable("MOONLINK_TEST_PORT"),out port)&&port>1024&&port<=65535){
            await v.ExecuteScriptAsync("window.testHost={name:'本机测试',id:'local-test',os:'测试设备',ip:'127.0.0.1:"+port+"',online:null};window.eventTypes=[];const deliver=engineMessage;engineMessage=data=>{window.eventTypes.push(data.engineEvent.event);return deliver(data)};startPair(window.testHost);void 0");
            await WaitFor(v,"task&&task.cmd==='pair'&&task.pin&&document.querySelectorAll('.pinCode b').length===4");
            await v.ExecuteScriptAsync("cancelFlow();void 0");
            await WaitFor(v,"task===null&&!document.querySelector('#modal').open&&eventTypes.includes('ended')");
            await v.ExecuteScriptAsync("launch(window.testHost);void 0");
            await WaitFor(v,"task===null&&eventTypes.includes('error')&&document.querySelector('#modal').open");
            var channel=await v.ExecuteScriptAsync("({stages:eventTypes,inlineError:!!document.querySelector('[data-cmd=retrySession]'),pinCleared:!document.querySelector('.pinCode')})");
            File.WriteAllText(Path.Combine(Engine.Root,"channel-test.json"),channel);
            await v.ExecuteScriptAsync("closeDlg();void 0");
        }
        await v.ExecuteScriptAsync("act('demo','')");
        await WaitFor(v,"demo && !busy && document.querySelector('.hero') && hosts.length===4");
        await Task.Delay(600);
        await v.ExecuteScriptAsync("document.querySelector('#toast').classList.remove('show')");
        await Task.Delay(300);
        using(var stream=File.Create(Path.Combine(Engine.Root,"native-demo.png")))
            await v.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        var hitTest=await v.ExecuteScriptAsync("(()=>{const bar=document.querySelector('#bar').getBoundingClientRect();return {dpi:devicePixelRatio,bar:bar.height,cells:[...document.querySelectorAll('.win button')].map(b=>{const r=b.getBoundingClientRect();return {id:b.dataset.id,w:r.width,h:r.height,fills:r.top===bar.top&&r.bottom===bar.bottom,clickable:[r.top+1,r.top+r.height/2,r.bottom-1].every(y=>document.elementFromPoint(r.left+r.width/2,y).closest('button')===b)}})}})()");
        File.WriteAllText(Path.Combine(Engine.Root,"caption-test.json"),hitTest);
        string hover=await v.ExecuteScriptAsync("(()=>{const r=document.querySelector('.exit').getBoundingClientRect();return {type:'mouseMoved',x:r.left+12,y:r.top+4}})()");
        await v.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",hover);
        await Task.Delay(230);
        using(var stream=File.Create(Path.Combine(Engine.Root,"native-close.png")))
            await v.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await v.ExecuteScriptAsync("launch(dev('home'));void 0");
        await WaitFor(v,"document.querySelector('#demoView .hudBar')");
        await v.ExecuteScriptAsync("if(!rehearsal.stats)demoAction('2')");
        await Task.Delay(280);
        using(var stream=File.Create(Path.Combine(Engine.Root,"native-preview-stream.png")))
            await v.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        Close();
    }
#endif
}
}
