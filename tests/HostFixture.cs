// SPDX-License-Identifier: GPL-3.0-only
// No desktop or credential data is written to the test report.
// This fixture is compiled with loopback-only bindings, audio and input disabled.
#if !HOST_FIXTURE
#error Requires HOST_FIXTURE
#endif
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Net.NetworkInformation;
using Json=System.Collections.Generic.Dictionary<string,object>;
namespace MoonLink {
static class HostFixture {
    static Engine engine=new Engine();
    static volatile string code="";
    static volatile bool paired=false,video=false,ended=false;
    static string failure="";
    static Json Decode(object o){return Engine.Serializer().Deserialize<Json>(Engine.Serializer().Serialize(o));}
    static Json Status(){return Decode(engine.Host.Snapshot());}
    static Json[] Rows(Json view,string key){return ((IEnumerable)view[key]).Cast<object>().OfType<Json>().ToArray();}
    static string Value(Json view,string key){return Engine.Get(view,key);}
    static void Require(bool yes,string text){if(!yes)throw new Exception(text);}
    static void Wait(Func<bool> test,int seconds,string phase){
        var timer=Stopwatch.StartNew();
        while(!test()){
            var state=Status();
            if(Value(state,"stage")=="error")throw new Exception("Service: "+Value(state,"detail"));
            if(timer.Elapsed.TotalSeconds>=seconds)throw new Exception("Timeout: "+phase+" "+failure);
            Thread.Sleep(80);
        }
    }
    static void Notification(object msg){
        var data=Decode(msg);
        if(data.ContainsKey("hostStatus")){
            var state=data["hostStatus"] as Json;
            Console.WriteLine("Host "+Value(state,"stage")+" active="+state["active"]+" pending="+Rows(state,"requests").Length+" authorized="+Rows(state,"clients").Length);
            return;
        }
        var e=data["engineEvent"] as Json;
        var eventName=Value(e,"event");
        Console.WriteLine("Client "+eventName);
        if(eventName=="pin")code=Value(e,"pin");
        if(eventName=="paired")paired=true;
        if(eventName=="connected")video=true;
        if(eventName=="error"||eventName=="failed")failure=Value(e,"message");
        if(eventName=="ended")ended=true;
    }
    static object Call(string cmd,params object[] args){
        var values=new Json{{"cmd",cmd},{"host","127.0.0.1:"+HostRuntime.Port},{"request",Guid.NewGuid().ToString("N")}};
        for(int i=0;i<args.Length;i+=2)values[(string)args[i]]=args[i+1];
        return engine.Handle(values);
    }
    static void Start(){
        Call("hostStart","input",false,"sound",false);
        Wait(()=>Value(Status(),"stage")=="on",125,"startup");
        var ports=new[]{HostRuntime.Port-5,HostRuntime.Port,HostRuntime.Port+1,HostRuntime.Port+21};
        var sockets=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(p=>ports.Contains(p.Port)).ToArray();
        Require(sockets.Length==4&&sockets.All(p=>p.Address.ToString()=="127.0.0.1"),"Only loopback listeners expected");
        Console.WriteLine("PASS all four service listeners are local");
    }
    static void Stop(){
        Call("hostStop");
        Wait(()=>Value(Status(),"stage")=="off",18,"stop");
        var sockets=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
        Require(!sockets.Any(p=>p.Port==HostRuntime.Port||p.Port==HostRuntime.Port+1),"Leftover host socket");
        Require(!engine.Sharing,"Leftover host job");
    }
    static void Pair(bool decline,bool mismatch=false){
        code="";paired=false;ended=false;failure="";
        Call("pair");
        Wait(()=>ended||(code.Length==4&&Rows(Status(),"requests").Length==1),25,"pairing");
        Require(!ended,"Pair ended without a request "+failure);
        var request=Rows(Status(),"requests").Single();
        string id=Value(request,"id");
        Console.WriteLine("Incoming request id length="+id.Length+" address="+Value(request,"address"));
        try{Call("hostPair","id",id,"pin","12","name","Invalid");throw new Exception("Short PIN accepted");}
        catch(ArgumentException){}
        if(mismatch) code=(code[0]=='9'?"0":"9")+code.Substring(1);
        if(decline)Call("hostDecline","id",id);
        else{
            try{Call("hostPair","id",id,"pin",code,"name","Fixture client");}
            catch(IOException){if(!mismatch)throw;}
        }
        code="";
        Wait(()=>ended,20,"approval");
        Require(paired==(!decline&&!mismatch),"Unexpected result "+failure);
        Wait(()=>Rows(Status(),"requests").Length==0,10,"clear pending pairing");
        Wait(()=>Rows(Status(),"clients").Length==(decline||mismatch?0:1),15,"authorization list");
        Console.WriteLine(decline?"PASS rejected":mismatch?"PASS incorrect PIN refused":"PASS accepted");
    }
    static void Watch(string defaults){
        var settings=Engine.Serializer().Deserialize<Json>(File.ReadAllText(defaults));
        settings["res"]="1280x720";settings["fps"]=30;settings["codec"]="H.264";
        settings["rate"]=6;settings["stats"]=true;settings["audio"]=true;
        settings["display"]="windowed";settings["capture"]="never";settings["optimize"]=false;
        settings["awake"]=false;settings["quitAfter"]=false;
        ended=false;failure="";
        Call("stream","app","Desktop","settings",settings);
        Wait(()=>video||ended,55,"video");
        Require(video,"Video did not connect "+failure);
        Wait(()=>(bool)Status()["active"]||ended,12,"host connected");
        Require(!ended,"Video interrupted "+failure);
        Thread.Sleep(4500);
        Require(!ended,"Video ended prematurely "+failure);
        engine.Stop();
        Wait(()=>ended,20,"close video");
        Wait(()=>!(bool)Status()["active"],10,"host disconnected");
        Console.WriteLine("PASS real Desktop stream and active indicator");
    }
    static int Main(string[] args){
        try{
            if(!File.Exists(Path.Combine(Engine.Root,"host-fixture-only"))||HostRuntime.Port!=53689||Engine.HostingAddress()!="127.0.0.1")
                throw new Exception("Build an isolated fixture first");
            engine.Notify=Notification;
            Start();
            Require(Rows(Status(),"clients").Length==0,"Use a fresh fixture");
            Pair(true);
            Pair(false,true);
            Pair(false);
            var saved=Rows(Status(),"clients").Single();
            var id=Value(saved,"id");
            Require(Value(saved,"name")=="Fixture client"&&(bool)saved["enabled"],"Expected an approved client");
            Stop();
            Start();
            Require(Value(Rows(Status(),"clients").Single(),"id")==id,"Client was not persisted");
            Console.WriteLine("PASS identity preserved after restart");
            var apps=(object[])Call("apps");
            Require(apps.Any(a=>Value(Decode(a),"name")=="Desktop"),"No desktop");
            Console.WriteLine("PASS Desktop in application list");
            if(args.Length==2&&args[1]=="--video")Watch(args[0]);
            Call("hostChange","id",id,"action","disable");
            Require(!(bool)Rows(Status(),"clients").Single()["enabled"],"Could not disable");
            Call("hostChange","id",id,"action","enable");
            Require((bool)Rows(Status(),"clients").Single()["enabled"],"Could not re-enable");
            Call("hostChange","id",id,"action","remove");
            Require(Rows(Status(),"clients").Length==0,"Could not remove");
            Console.WriteLine("PASS disable / enable / revoke");
            Stop();
            Call("hostStart","input",false,"sound",false);Stop();
            Console.WriteLine("PASS cancelled startup and clean exit");
            return 0;
        }catch(Exception e){
            Console.Error.WriteLine(e.ToString().Replace(code.Length==4?code:"<never>","[redacted]"));
            return 1;
        }finally{engine.Stop();engine.ShutDownHost();}
    }
}
}
