// Exercise the same native WebView2 application in two independent disposable profiles.
// No command is read from the environment or the network. Only an ephemeral test PIN
// is relayed over the child processes' anonymous stdin/stdout pipes.
#if !HOST_FIXTURE || !TEST_HOST_WINDOW
#error Compile with the loopback-only host and private UI test profile.
#endif
using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Drawing;
using System.Drawing.Imaging;
using Microsoft.Web.WebView2.Core;
namespace MoonLink {
internal sealed partial class Window {
    static readonly bool First=File.Exists(Path.Combine(Engine.Root,"side-a"));
    static object LocalPeer(){
        if(Engine.HostingAddress()!="127.0.0.1"||HostRuntime.Port!=53689)throw new Exception("Expected loopback");
        return new{ready=true,selfIp="127.0.0.1",self=First?"Test A":"Test B",engine=true,installed=true,peers=new[]{
            new{id="other",ip="127.0.0.1:53689",name=First?"Test B":"Test A",online=true,os="Windows",mobile=false,type="pc"}
        }};
    }
    static void WriteTest(string value){Console.WriteLine(value);Console.Out.Flush();}
    static async Task<string> ReadTest(){
        var input=Task.Run(()=>Console.In.ReadLine());
        if(await Task.WhenAny(input,Task.Delay(130000))!=input)throw new Exception("Pipe timeout");
        var s=await input;
        if(s==null)throw new Exception("Pipe closed");
        return s;
    }
    static async Task Signal(string name){
        if(await ReadTest()!=name)throw new Exception("Unexpected transition "+name);
    }
    static async Task Expect(CoreWebView2 v,string condition,string name,int timeout=25){
        var start=DateTime.UtcNow;
        while(DateTime.UtcNow-start<TimeSpan.FromSeconds(timeout)){
            if(await v.ExecuteScriptAsync("!!("+condition+")")=="true")return;
            await Task.Delay(95);
        }
        string state=await v.ExecuteScriptAsync("({host:sharing.stage,detail:sharing.detail,page,mode,modal:$('mt')?.textContent,cmd:task?.cmd,err:task?.error||lastFailed?.error,requestCount:sharing.requests.length,clients:sharing.clients.length,toast:$('toast')?.textContent,paired:!!dev('other')?.core?.paired})");
        throw new Exception(name+" timed out. "+state);
    }
    static Task Press(CoreWebView2 v,string selector){
        return v.ExecuteScriptAsync("document.querySelector('"+selector+"')?.click();void 0");
    }
    async Task HostSide(CoreWebView2 v){
        await Signal("serve");
        await Press(v,"nav [data-id=receive]");
        await Expect(v,"page==='receive'&&!serving()","host page");
        await Press(v,"[data-id=hostInput]");
        await Press(v,"[data-id=hostSound]");
        await Expect(v,"!hostPrefs().input&&!hostPrefs().sound","view only");
        await Press(v,"[data-id=allowHost]");
        await Expect(v,"['on','error'].includes(sharing.stage)","start",120);
        if(await v.ExecuteScriptAsync("sharing.stage==='error'")=="true")throw new Exception("Host failed "+await v.ExecuteScriptAsync("sharing.detail"));
        if(!hostTray.Visible)throw new Exception("No tray indicator");
        WriteTest("serving");
        var pin=await ReadTest();
        if(!Regex.IsMatch(pin,@"\A[0-9]{4}\z"))throw new Exception("Missing local test PIN");
        await Expect(v,"mode==='incoming'&&$('incomingCode')&&sharing.requests.length===1","incoming dialog");
        await v.ExecuteScriptAsync("$('incomingCode').value='"+pin+"';void 0");
        pin=null;
        await Press(v,"#modal [data-cmd=hostAccept]");
        await Expect(v,"!$('modal').open&&sharing.clients.length===1","accept");
        WriteTest("granted");
        await Expect(v,"sharing.active&&$('hostDetail').classList.contains('alert')","active notice",60);
        if(notice==null||!notice.Visible||!notice.TopMost)throw new Exception("No local stop-sharing control");
        using(var bitmap=new Bitmap(notice.Width,notice.Height)){
            notice.DrawToBitmap(bitmap,new Rectangle(0,0,notice.Width,notice.Height));
            bitmap.Save(Path.Combine(Engine.Root,"local-notice.png"),ImageFormat.Png);
        }
        using(var stream=File.Create(Path.Combine(Engine.Root,"local-host.png")))
            await v.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        WriteTest("visible");
        await Signal("disconnect");
        if(First){
            notice.TestStop();
        }else{
            await Expect(v,"!sharing.active","client hung up");
            await Press(v,".hostClient [data-cmd=hostDisable]");
            await Expect(v,"sharing.clients[0]?.enabled===false","disable");
            await Press(v,".hostClient [data-cmd=hostEnable]");
            await Expect(v,"sharing.clients[0]?.enabled===true","enable");
            await Press(v,".hostClient [data-cmd=hostRemove]");
            await Press(v,"#modal [data-cmd=hostConfirmRemove]");
            await Expect(v,"!$('modal').open&&sharing.clients.length===0","remove");
            await Press(v,".win .exit");
            await Expect(v,"$('modal').open&&document.querySelector('[data-cmd=hostExit]')","guard closing");
            await Press(v,"#modal [data-cmd=close]");
            await Press(v,"[data-id=allowHost]");
        }
        await Expect(v,"sharing.stage==='off'","host off");
        if(notice!=null||hostTray.Visible||engine.Sharing)throw new Exception("Lingering host state");
        WriteTest("stopped");
    }
    async Task ControllerSide(CoreWebView2 v){
        await Signal("connect");
        await Press(v,"nav [data-id=devices]");
        await Expect(v,"dev('other')&&document.querySelector('main [data-cmd=quick]')","device card");
        await Press(v,"main [data-cmd=quick]");
        await Press(v,"#modal [data-cmd=doPair]");
        await Expect(v,"task?.cmd==='pair'&&task.pin?.length===4","PIN");
        var digits=(await v.ExecuteScriptAsync("task.pin")).Trim('"');
        if(!Regex.IsMatch(digits,@"\A[0-9]{4}\z"))throw new Exception("Invalid digits");
        WriteTest(digits);digits=null;
        await Expect(v,"!task&&$('mt')?.textContent==='配对成功'&&dev('other')?.core?.paired","saved identity");
        WriteTest("paired");
        await Press(v,"#modal [data-cmd=desktop]");
        await Expect(v,"task?.connected","desktop",60);
        WriteTest("connected");
        await Signal("end");
        if(First){
            await v.ExecuteScriptAsync("cancelFlow();void 0");
        }
        await Expect(v,"!task","stream end",35);
        await v.ExecuteScriptAsync("closeDlg(true);void 0");
        WriteTest("ended");
    }
    async Task VerifyLocalHostWindow(CoreWebView2 v){
        if(!File.Exists(Path.Combine(Engine.Root,"side-a"))&&!File.Exists(Path.Combine(Engine.Root,"side-b")))
            throw new Exception("Test profile required");
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        await Expect(v,"native&&!demo&&!busy&&$('summary')&&net.ready","boot");
        await v.ExecuteScriptAsync("Object.assign(store.settings,{res:'1280x720',fps:30,rate:6,stats:true,codec:'H.264',audio:true,display:'windowed',capture:'never',optimize:false,awake:false});void 0");
        if(First){await HostSide(v);await ControllerSide(v);}
        else{await ControllerSide(v);await HostSide(v);}
        WriteTest("complete");
        await Signal("close");
        Close();
    }
}
}
