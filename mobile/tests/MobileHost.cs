// SPDX-License-Identifier: GPL-3.0-only
// Loopback test host for simulators. No image, name, identifier, seed or PIN is logged.
#if !HOST_FIXTURE || !TEST_MESH
#error Isolated fixture build only
#endif
using System;
using System.Collections;
using System.Linq;
using System.IO;
using System.Threading;
using System.Net.NetworkInformation;
using Json=System.Collections.Generic.Dictionary<string,object>;
namespace MoonLink {
static class MobileHost {
    static Engine engine=new Engine();
    static Json Decode(object o){return Engine.Serializer().Deserialize<Json>(Engine.Serializer().Serialize(o));}
    static Json[] Rows(Json view,string key){return ((IEnumerable)view[key]).Cast<object>().OfType<Json>().ToArray();}
    static void Log(string s){Console.WriteLine(s);Console.Out.Flush();}
    static int Main(){
        try{
            if(HostRuntime.Port!=53689||!File.Exists(Path.Combine(Engine.Root,"host-fixture-only"))||
              !File.ReadAllText(Path.Combine(Engine.Root,"MoonLink.network")).StartsWith("moonlink://127.0.0.1:52443#")||
              Engine.HostingAddress()!="127.0.0.1"||!engine.Network.Personal)return 2;
            engine.Notify=delegate(object data){};
            engine.Network.Snapshot();
            for(int i=0;i<120&&!engine.Network.Ready;i++)Thread.Sleep(100);
            if(!engine.Network.Ready)return 3;
            engine.Host.Start(false,false,false);
            Log("started");
            for(string cmd;(cmd=Console.ReadLine())!=null;){
                if(cmd=="quit")break;
                var view=Decode(engine.Network.Snapshot());
                var status=Decode(engine.Host.Snapshot());
                var waiting=Rows(view,"waiting");
                var peers=Rows(view,"peers");
                var session=(Json)view["session"];
                if(cmd=="admit"&&waiting.Length==1&&peers.Length==0){
                    engine.Network.Command("meshMember",new Json{{"peer",Engine.Get(waiting[0],"id")},{"action","memberAdd"}});
                    Log("admitted");continue;
                }
                if(cmd=="remove"&&peers.Length==1){
                    engine.Network.Command("meshMember",new Json{{"peer",Engine.Get(peers[0],"key")},{"action","memberRemove"}});
                    Log("removed");continue;
                }
                if(cmd=="stop"){engine.Network.Stop();Log("stopped");continue;}
                if(cmd=="status"){
                    var ports=new[]{53684,53689,53690,53710};
                    var sockets=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(p=>ports.Contains(p.Port)).ToArray();
                    if(!sockets.All(p=>p.Address.ToString()=="127.0.0.1"))throw new Exception("Binding");
                    Log(Engine.Serializer().Serialize(new{stage=Engine.Get(status,"stage"),streaming=status["active"],
                        route=Engine.Get(session,"route"),known=session["known"],established=session["connected"],listeners=sockets.Length,
                        peers=peers.Length,waiting=waiting.Length,clients=Rows(status,"clients").Length}));
                    continue;
                }
                Log("no");
            }
            return 0;
        }catch(Exception e){Log("failed "+e.GetType().Name+" "+e.Message);return 1;}
        finally{engine.Stop();engine.ShutDownHost();engine.CloseNetwork();}
    }
}
}
