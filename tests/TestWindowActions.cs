using System;
using System.IO;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
class TitleCheck {
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    static Form mainWindow;
    static WebView2 view;
    static int result = 1;
    static string phase = "ready";
    static void Trace(string status){File.AppendAllText("actions.txt",status+"\r\n");}
    static async Task DelayFor(Func<bool> met,string label) {
        for(int i=0;i<110;i++){if(met())return;await Task.Delay(100);}
        throw new Exception(label);
    }
    static async Task Click(string id,bool top) {
        var v=view.CoreWebView2;
        foreach(string ev in new[]{"mouseMoved","mousePressed","mouseReleased"}){
            var payload=await v.ExecuteScriptAsync("(()=>{const b=document.querySelector('#bar .win ."+id+"').getBoundingClientRect();return {type:'"+ev+"',x:b.left+b.width/2,y:b."+(top?"top+3":"bottom-3")+",button:'left',buttons:"+(ev=="mousePressed"?1:0)+",clickCount:1}})()");
            await v.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",payload);
            if(ev!="mouseReleased")await Task.Delay(45);
        }
    }
    static async Task Current(FormWindowState state,string control) {
        await DelayFor(()=>mainWindow.WindowState==state,"expected "+state);
        if(state!=FormWindowState.Minimized){
            var v=view.CoreWebView2;
            await Task.Delay(260);
            string ok=await v.ExecuteScriptAsync("(()=>{let b=document.querySelector('#bar .win .max'),r=b.getBoundingClientRect(),a=document.querySelector('#bar').getBoundingClientRect();return b.getAttribute('aria-label')==='"+(state==FormWindowState.Maximized?"还原":"最大化")+"'&&a.top===r.top&&a.bottom===r.bottom&&!!b.querySelector('."+(state==FormWindowState.Maximized?"restoreIcon":"maximizeIcon")+"').offsetWidth})()");
            if(ok!="true")throw new Exception("Icon or cell bounds after "+state);
        }
        Trace("PASS "+control+" => "+state);
    }
    static async void InvokeTest(object sender,EventArgs args) {
        try{
            await DelayFor(()=>view.CoreWebView2!=null && view.CoreWebView2.Source=="https://moonlink.invalid/","webview");
            var v=view.CoreWebView2;
            for(int i=0;i<115;i++){
                if(await v.ExecuteScriptAsync("!!document.querySelector('#bar .win .exit')&&!busy")=="true")break;
                await Task.Delay(100);
            }
            var profile=v.Environment.UserDataFolder;
            if(!Path.GetFullPath(profile).StartsWith(AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase))throw new Exception("expected private profile");
            await Current(FormWindowState.Normal,"initial");
            await Click("max",true);
            await Current(FormWindowState.Maximized,"upper edge maximize");
            await Click("max",false);
            await Current(FormWindowState.Normal,"lower edge restore");
            await Click("min",false);
            await Current(FormWindowState.Minimized,"lower edge minimize");
            mainWindow.WindowState=FormWindowState.Normal;
            await Current(FormWindowState.Normal,"taskbar restore");
            phase="close";
            await Click("exit",true);
            await Task.Delay(900);
            if(!mainWindow.IsDisposed)throw new Exception("exit still open");
        }catch(Exception e){if(result!=0){Trace("FAIL "+e.ToString());mainWindow.Close();}}
    }
    [STAThread]
    public static int Main(){
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"TestProfile"));
        var a=Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"MoonLink.exe"));
        mainWindow=(Form)Activator.CreateInstance(a.GetType("MoonLink.Window"),true);
        view=(WebView2)mainWindow.Controls[0];
        mainWindow.Shown+=InvokeTest;
        mainWindow.FormClosed+=(s,e)=>{if(phase=="close"){Trace("PASS upper edge exit => Closed");result=0;}};
        Application.Run(mainWindow);return result;
    }
}
