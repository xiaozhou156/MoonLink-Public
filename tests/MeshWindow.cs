// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Threading.Tasks;
using System.Text;
using Microsoft.Web.WebView2.Core;
namespace MoonLink {
internal sealed partial class Window {
 static readonly bool First=File.Exists(Path.Combine(Engine.Root,"side-a"));
 static void Announce(string s){Console.WriteLine(s);Console.Out.Flush();}
 static async Task<string> Command(){
   var t=Task.Run(()=>Console.In.ReadLine());
   if(await Task.WhenAny(t,Task.Delay(100000))!=t)throw new Exception("Fixture command timeout");
   var s=await t;if(s==null)throw new Exception("Command pipe closed");
   return s;
 }
 static async Task Wait(CoreWebView2 v,string check,int seconds=25){
   var when=DateTime.UtcNow;
   while((DateTime.UtcNow-when).TotalSeconds<seconds){
     if(await v.ExecuteScriptAsync("!!("+check+")")=="true")return;
     await Task.Delay(100);
   }
   var state=await v.ExecuteScriptAsync("({page,mode,busy,stage:sharing.stage,hint:sharing.detail,waiting:net.waiting?.length,network:net.meshState,flow:!!meshFlow,online:net.peers?.map(x=>[x.online,x.serving]),s:net.session?[!!net.session.sid,net.session.host,net.session.known,net.session.connected,net.session.route]:[],ctrl:task?.cmd,t:task?.status,err:lastFailed?.error,clients:sharing.clients?.length,title:$('mt')?.textContent,msg:$('modal')?.querySelector('p')?.textContent,toast:$('toast')?.textContent})");
   throw new Exception((First?"A ":"B ")+check+" timed out "+state);
 }
 static Task Press(CoreWebView2 v,string selector){
   return v.ExecuteScriptAsync("document.querySelector('"+selector+"')?.click();void 0");
 }
 static async Task CaptureTest(CoreWebView2 v,string name){
   await Task.Delay(250);
   using(var file=File.Create(Path.Combine(Engine.Root,name+".png")))await v.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
 }
 async Task VerifyLocalHostWindow(CoreWebView2 v){
   if(!First&&!File.Exists(Path.Combine(Engine.Root,"side-b")))throw new Exception("No disposable profile");
   Console.OutputEncoding=new UTF8Encoding(false);
   await Wait(v,"native&&net.mesh&&!busy&&(net.ready||net.meshState==='unregistered')");
   bool personal=engine.Network.Personal;
   if(personal){
    await Wait(v,"net.personal&&!document.querySelector('[data-id=receive],[data-id=allowHost]')");
    await v.ExecuteScriptAsync("window.promptSeen=false;new MutationObserver(()=>{if(net.personal&&(document.querySelector('[data-cmd=meshReview],[data-cmd=meshAccept],[data-id=receive],[data-id=allowHost]')||calling()||mode==='meshIncoming'))window.promptSeen=true}).observe(document.body,{childList:true,subtree:true});void 0");
   }
   await v.ExecuteScriptAsync("Object.assign(store.settings,{res:'1280x720',fps:30,rate:4,stats:true,codec:'H.264',audio:true,display:'windowed',capture:'never',optimize:false,awake:false});store.share={input:false,sound:false,extras:false};window.codesSeen=false;new MutationObserver(()=>{if(document.querySelector('.pinCode,#incomingCode'))window.codesSeen=true}).observe(document.body,{subtree:true,childList:true});void 0");
   string restart=Path.Combine(Engine.Root,"restart-test");
   if(personal&&File.Exists(restart)){
    await Wait(v,"net.ready&&net.peers?.length===1&&net.peers[0].paused&&sharing.stage==='on'&&!promptSeen",90);
    Announce("reopened-paused");
   }else if(File.Exists(restart)){
    bool on=File.ReadAllText(restart)=="on";
    await Press(v,"nav [data-id=receive]");
    await Wait(v,"net.ready&&page==='receive'&&"+(on?"sharing.wanted&&sharing.stage==='on'":"!sharing.wanted&&sharing.stage==='off'"),90);
    if(File.ReadAllText(Path.Combine(NetworkService.Dir,"hosting.txt"))!=(on?"on":"off"))throw new Exception("Wrong saved preference");
    Announce(on?"reopened-on":"reopened-off");
   }else{
   if(First){
    await Wait(v,"net.isOwner&&net.waiting?.length===1&&document.querySelector('[data-cmd=meshAdd]')");
    await CaptureTest(v,"membership");
    await Press(v,"[data-cmd=meshAdd]");
   }else{
    await CaptureTest(v,"apply");
    // Both peers share one real display. This peer deliberately opts out before
    // joining so it never competes with the default host for its encoder.
    if(personal){
      // Both test processes share one Windows session, display and encoder.
      // Only the fixture may pause one encoder while exercising the other.
      if(engine.Network.Ready||engine.Sharing)throw new Exception("Unregistered device became available");
      engine.Host.Disable();
    }else{
      await Press(v,"nav [data-id=receive]");
      await Wait(v,"page==='receive'&&sharing.wanted&&!serving()");
      await Press(v,"[data-id=allowHost]");
      await Wait(v,"!sharing.wanted&&!serving()");
      await Press(v,"nav [data-id=devices]");
    }
    await Press(v,"[data-cmd=meshJoin]");
   }
   await Wait(v,"net.ready&&net.peers?.length===1&&!net.waiting?.length&&hosts.some(d=>d.mesh)");
   Announce("ready");
   }
   for(;;){
    string cmd=await Command();
    if(personal)await Wait(v,"!window.promptSeen&&!window.codesSeen&&!calling()&&!document.querySelector('[data-id=receive],[data-id=allowHost]')",2);
    switch(cmd){
    case "personal":
      await Press(v,"nav [data-id=devices]");
      await Wait(v,"net.personal&&net.ready&&sharing.stage==='on'&&!document.body.innerText.includes('本机被控')&&!document.querySelector('[data-id=allowHost]')",90);
      if(disableHost.Available)throw new Exception("Idle tray shows old access control");
      await CaptureTest(v,"personal");
      await Press(v,"[data-cmd=self]");
      await Wait(v,"$('modal').open&&!$('modal').innerText.includes('本机被控')");
      await Press(v,"#modal [data-cmd=close]");
      await Press(v,"nav [data-id=settings]");
      await Press(v,"[data-cmd=pane][data-id=advanced]");
      await Wait(v,"!!document.querySelector('#localStreamSettings [data-id=hostInput]')&&!document.querySelector('[data-id=allowHost]')");
      await Press(v,"nav [data-id=devices]");
      Announce(cmd);break;
    case "prefs":
      await Press(v,"nav [data-id=settings]");
      await Press(v,"[data-cmd=pane][data-id=advanced]");
      await Wait(v,"!hostPrefs().input&&!document.querySelector('[data-id=hostInput]').disabled");
      await Press(v,"[data-id=hostInput]");
      await Wait(v,"hostPrefs().input&&sharing.input&&sharing.stage==='on'&&!hostBusy",60);
      await Press(v,"[data-id=hostInput]");
      await Wait(v,"!hostPrefs().input&&!sharing.input&&sharing.stage==='on'&&!hostBusy",60);
      await v.ExecuteScriptAsync("$('localStreamSettings').scrollIntoView();void 0");
      await CaptureTest(v,"settings");
      await Press(v,"nav [data-id=devices]");
      Announce(cmd);break;
    case "switchProfile":
      await Press(v,"nav [data-id=network]");
      await Press(v,"[data-cmd=meshSetup]");
      await Wait(v,"!!$('meshCode')");
      // Never leave the fixture's loopback network. An imported profile with
      // the same public cert on a different endpoint is not the private build.
      var alt=File.ReadAllText(Path.Combine(Engine.Root,"MoonLink.network")).Replace(":52443#",":52444#");
      if(!alt.StartsWith("moonlink://127.0.0.1:52444#"))throw new Exception("Unexpected network profile");
      await v.ExecuteScriptAsync("$('meshCode').value='"+alt+"';void 0");
      await Press(v,"[data-cmd=meshImport]");
      await Wait(v,"net.mesh&&!net.personal&&!net.ready&&!serving()&&document.querySelector('nav [data-id=receive]')&&!$('modal').open",30);
      if(engine.Network.Personal||engine.Sharing)throw new Exception("Personal access carried across networks");
      await Press(v,"nav [data-id=network]");
      await Press(v,"[data-cmd=meshSetup]");
      await Press(v,"[data-cmd=meshBundled]");
      await Wait(v,"net.personal&&net.ready&&sharing.stage==='on'&&!document.querySelector('nav [data-id=receive]')",60);
      Announce(cmd);break;
    case "hold":
      engine.Host.Disable();
      await Wait(v,"!serving()&&!sharing.wanted");
      Announce(cmd);break;
    case "release":
      engine.Host.Enable(false,false,false);
      await Wait(v,"sharing.stage==='on'",90);
      Announce(cmd);break;
    case "block":
    case "unblock":
      await Press(v,"nav [data-id=network]");
      var action=cmd=="block"?"meshPause":"meshResume";
      await Wait(v,"!!document.querySelector('[data-cmd="+action+"]')");
      await Press(v,"[data-cmd="+action+"]");
      await Wait(v,cmd=="block"?"net.peers[0].paused":"!net.peers[0].paused");
      await CaptureTest(v,cmd);
      Announce(cmd);break;
    case "removeMember":
      await Press(v,"nav [data-id=network]");
      await Press(v,"[data-cmd=meshRemove]");
      await Wait(v,"!!document.querySelector('[data-cmd=meshRemoveConfirm]')");
      await Press(v,"[data-cmd=meshRemoveConfirm]");
      await Wait(v,"!net.peers.length&&!net.session.sid&&net.ready");
      Announce(cmd);break;
    case "removed":
      await Wait(v,"!serving()&&!net.ready&&!net.session.sid&&['rejected','unregistered'].includes(net.meshState)");
      Announce(cmd);break;
    case "noticeStop":
      if(notice==null||!notice.Visible||!disableHost.Available||disableHost.Text!="断开当前共享")throw new Exception("Missing disconnect action");
      notice.TestStop();
      await Wait(v,"!net.session?.sid&&!sharing.active&&sharing.stage==='on'",90);
      Announce(cmd);break;
    case "dropped":
      await Wait(v,"!task&&!meshFlow&&!net.session?.sid",30);
      await v.ExecuteScriptAsync("if($('modal').open)closeDlg(true);void 0");
      Announce(cmd);break;
    case "auto":
      await Press(v,"nav [data-id=receive]");
      await Wait(v,"net.ready&&sharing.wanted&&sharing.stage==='on'&&document.querySelector('[data-id=allowHost]').getAttribute('aria-checked')==='true'",90);
      await CaptureTest(v,"auto");
      Announce("auto");break;
    case "offline":
      await Wait(v,"net.meshState==='offline'&&!serving()&&sharing.stage==='off'",30);
      Announce("offline");break;
    case "disabled":
      await Wait(v,"net.ready&&!serving()&&!sharing.wanted");
      if(File.ReadAllText(Path.Combine(NetworkService.Dir,"hosting.txt"))!="off")throw new Exception("Opt-out was lost");
      Announce("disabled");break;
    case "serve":
      await Press(v,"nav [data-id=receive]");
      await Wait(v,"page==='receive'&&!serving()&&!hostPrefs().input&&!hostPrefs().sound");
      await Press(v,"[data-id=allowHost]");
      await Wait(v,"sharing.stage==='on'",90);
      await CaptureTest(v,"serving");
      Announce("serving");break;
    case "want":
    case "via":
      await Press(v,"nav [data-id=devices]");
      await Wait(v,"net.peers[0]?.serving&&document.querySelector('main [data-cmd=quick]')");
      await CaptureTest(v,"device");
      await v.ExecuteScriptAsync("store.routePolicy='"+(cmd=="via"?"https":"auto")+"';store.settings.display='"+(cmd=="via"?"borderless":"windowed")+"';void 0");
      await Press(v,"main [data-cmd=quick]");
      Announce("connecting");break;
    case "deny":
    case "accept":
      await Wait(v,"mode==='meshIncoming'&&calling()&&!$('incomingCode')&&document.querySelector('#modal [data-cmd=meshAccept]')");
      if(cmd=="accept")await CaptureTest(v,"authorize");
      await Press(v,cmd=="accept"?"#modal [data-cmd=meshAccept]":"#modal [data-cmd=meshDeny]");
      Announce(cmd);break;
    case "denied":
      await Wait(v,"mode==='meshError'&&!task&&!meshFlow&&!net.session.sid");
      await Press(v,"#modal [data-cmd=close]");
      Announce("denied");break;
    case "playing":
      await Wait(v,"task?.connected&&net.session.connected&&!window.codesSeen&&hosts.find(d=>d.mesh)?.core?.paired",32);
      await Wait(v,File.Exists(Path.Combine(Engine.Root,"fixture-block-ice"))?"store.routePolicy==='auto'&&net.session.route==='https'":"store.routePolicy==='https'?net.session.route==='https':['p2p','direct'].includes(net.session.route)");
      await Wait(v,"net.session.videoBytes>32000&&task?.connected",12);
      for(int i=0;i<60&&engine.WindowReady=="";i++)await Task.Delay(50);
      if(engine.WindowReady!="present")throw new Exception("Missing first frame or unexpected startup timeout");
      await Wait(v,"task.settings.rate===(net.session.route==='https'?2:4)&&store.settings.rate===4");
      await Wait(v,"task.nativeRoute?.includes(net.session.route==='https'?'HTTPS':'P2P')",8);
      Console.Error.WriteLine(await v.ExecuteScriptAsync("({path:net.session.route,videoBytes:net.session.videoBytes})"));
      Announce("playing");break;
    case "visible":
      await Wait(v,"sharing.active&&sharing.clients.length===1&&net.session.connected&&!window.codesSeen",39);
      // WebView replies and the native form's BeginInvoke are asynchronous.
      for(int i=0;i<20&&(notice==null||!notice.Visible);i++)await Task.Delay(50);
      if(notice==null||!notice.Visible||!notice.TopMost)throw new Exception("Missing local disclosure");
      await CaptureTest(v,"active-host");
      await Press(v,"nav [data-id=network]");
      await Wait(v,"page==='network'&&document.querySelector('#relayLimit')");
      await Wait(v,"net.session.videoBytes>0");
      await CaptureTest(v,"line");
      if(personal){
        await Wait(v,"!!document.querySelector('[data-cmd=meshEndShare]')&&!promptSeen&&!codesSeen");
      }else{
        await Press(v,"nav [data-id=receive]");
        await Wait(v,"page==='receive'&&!!document.querySelector('#hostClients')");
      }
      Announce("visible");break;
    case "tray":
    case "end":
      if(!engine.Streaming||!hostTray.Visible||!disconnectStream.Available)throw new Exception("Disconnect unavailable");
      if(cmd=="tray")disconnectStream.PerformClick();
      else await v.ExecuteScriptAsync("cancelFlow();void 0");
      await Wait(v,"!task&&!meshFlow&&!net.session?.sid",25);
      if(engine.Streaming||disconnectStream.Available)throw new Exception("Stale tray disconnect");
      Announce("ended");break;
    case "idle":
      await Wait(v,"!sharing.active&&!net.session.sid&&sharing.stage==='on'&&!$('modal').open");
      Announce("idle");break;
    case "pause":
      await Press(v,"#hostClients [data-cmd=hostDisable]");
      await Wait(v,"sharing.clients.length===1&&!sharing.clients[0].enabled&&!hostBusy");
      Announce("pause");break;
    case "resume":
      await Press(v,"#hostClients [data-cmd=hostEnable]");
      await Wait(v,"sharing.clients[0]?.enabled&&!hostBusy");
      Announce("resume");break;
    case "revoke":
      await Press(v,"#hostClients [data-cmd=hostRemove]");
      await Wait(v,"!!document.querySelector('#modal [data-cmd=hostConfirmRemove]')");
      await Press(v,"#modal [data-cmd=hostConfirmRemove]");
      await Wait(v,"!sharing.clients.length&&!hostBusy&&!$('modal').open");
      Announce("revoke");break;
    case "stop":
      await Press(v,"[data-id=allowHost]");
      await Wait(v,"sharing.stage==='off'&&!sharing.wanted");
      Announce("stopped");break;
    case "close":exitApproved=true;Close();return;
    default:throw new Exception("Unknown fixture command");
    }
   }
 }
}
}
