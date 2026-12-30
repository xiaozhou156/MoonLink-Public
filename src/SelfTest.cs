using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using Json=System.Collections.Generic.Dictionary<string,object>;

namespace MoonLink {
    internal class SelfTest {
        static int tests;
        static void Check(bool pass,string name){ if(!pass)throw new Exception("FAIL "+name); tests++; }
        static void Reject(Action f,string name){try{f();}catch(ArgumentException){tests++;return;}throw new Exception("Unexpected acceptance: "+name);}
        static string Run(string exe,string args) {
            var info=new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(exe),RedirectStandardOutput=true,RedirectStandardError=true};
            using(var p=Process.Start(info)){
                var o=p.StandardOutput.ReadToEndAsync(); var e=p.StandardError.ReadToEndAsync();
                if(!p.WaitForExit(12000)||p.ExitCode!=0)throw new Exception("Command failed: "+args);
                return o.Result;
            }
        }
        public static void Main(string[] args) {
            var player=Path.GetFullPath(args[0]);
            string[] actions={"pair","quit","list","stream"};
            foreach(string a in actions)Check(Run(player,a+" --help").Contains(a+" <host>"),a);
            string help=Run(player,"stream --help");
            var flags=Regex.Matches(help,@"(?m)^  --([a-zA-Z0-9-]+)\s").Cast<Match>().Select(m=>m.Groups[1].Value)
              .Where(k=>!new[]{"help-all","720","1080","1440","4K"}.Contains(k)).Distinct().ToList();
            var settings=Engine.Serializer().Deserialize<Json>(File.ReadAllText(args[1]));
            var h="100.64.1.2";
            var normal=Engine.StreamArgs(h,"Desktop",settings);
            Check(normal.Contains("--absolute-mouse")&&normal.Contains("--bitrate 20000")&&normal.Contains("--no-quit-after"),"defaults");
            foreach(var k in settings.Keys.ToArray())if(settings[k] is bool)settings[k]=!(bool)settings[k];
            Check(Engine.StreamArgs(h,"Desktop",settings)=="stream "+h+" \"Desktop\"","inherit");
            settings["inherit"]=false;settings["packet"]=1120;settings["rate"]=500;settings["fps"]=120;settings["res"]="3840x2160";
            settings["codec"]="AV1";settings["decoder"]="hardware";settings["sound"]="7.1-surround";settings["capture"]="always";
            var custom=Engine.StreamArgs(h,"Steam Big Picture",settings);
            Check(custom.Contains("--no-absolute-mouse")&&custom.Contains("--no-vsync")&&custom.Contains("--no-frame-pacing"),"input and vsync");
            Check(custom.Contains("--bitrate 500000")&&custom.Contains("--resolution 3840x2160")&&custom.Contains("--fps 120"),"4k120 500");
            Check(custom.Contains("--video-codec AV1")&&custom.Contains("--audio-config 7.1-surround")&&custom.Contains("--video-decoder hardware"),"audio + codec");
            settings["vsync"]=true;
            string third=Engine.StreamArgs(h,"Desktop",settings);
            var generated=Regex.Matches(normal+" "+custom+" "+third,@"--([a-zA-Z0-9-]+)").Cast<Match>().Select(m=>m.Groups[1].Value).Distinct().ToList();
            foreach(string f in flags)Check(generated.Contains(f),"Missing "+f);
            foreach(string f in generated)Check(flags.Contains(f),"Unknown "+f);
            foreach(string a in new[]{normal,custom,third})Check(Run(player,a+" --help").Contains("stream <host>"),"Moonlight accepts option set");
            settings["rate"]=0.5m;settings["fps"]=9999;settings["res"]="8192x8192";
            Check(Engine.StreamArgs("pc-1.ts.net","Desktop",settings).Contains("--bitrate 500 "),"min bitrate");
            settings["rate"]=149.5m;
            Check(Engine.StreamArgs("192.168.1.9","Game",settings).Contains("--bitrate 149500 "),"half step");
            settings["rate"]=500.5m;Reject(()=>Engine.StreamArgs(h,"Desktop",settings),"max bitrate");
            settings["rate"]=12.1m;Reject(()=>Engine.StreamArgs(h,"Desktop",settings),"step");
            settings["rate"]=50;settings["fps"]=9;Reject(()=>Engine.StreamArgs(h,"Desktop",settings),"min fps");
            settings["fps"]=60;settings["res"]="300x8200";Reject(()=>Engine.StreamArgs(h,"Desktop",settings),"max resolution");
            foreach(var bad in new[]{"","-abc","127.0.0.1 --help","a/b","300.2.2.2","test:65536","[::1]:0","test:-4","http://pc"})Reject(()=>Engine.ValidateHost(bad),"invalid host");
            foreach(var bad in new[]{"--help","\"abc","x\nz","foo\\"})Reject(()=>Engine.StreamArgs(h,bad,settings),"invalid app");
            Check(Engine.Route("pong via DERP(abc) in 91ms\npong via 1.2.3.4:123 in 12.5ms")[0]=="P2P 直连","route upgrade");
            Check(Engine.Route("pong via DERP(abc) in 91ms")[0]=="DERP 中继","DERP");
            Check(Engine.Route("pong via peer-relay(abc) in 99ms")[0]=="节点中继","peer relay");
            Check(Engine.Route("no response")[0]=="未检测到路径","unreachable");
            Check(Engine.WakePayload("00:11:22:33:44:55").Length==102,"WOL format");
            Reject(()=>Engine.WakePayload("ff:ff:ff:ff:ff:ff"),"invalid MAC");
            string csv="Name, ID, HDR Support, App Collection Game, Hidden, Direct Launch, Boxart URL\r\n\"Desktop\",1,false,false,false,false,\"qrc:/res/no_app_image.png\"\r\n\"Game, Test\",2,true,false,false,false,\"qrc:/res/no_app_image.png\"";
            Check(Engine.Apps(csv,player).Length==2,"app parser");
            var original=Preferences.Defaults();
            string sample="[General]\r\nwidth=1920\r\nlanguage=3\r\nmdns=false\r\n\r\n[hosts]\r\n1\\hostname=fixture\r\n";
            Preferences.Edit(sample,original,true);
            Check(Engine.Get(original,"language")=="3"&&Engine.Get(original,"mdns")=="false","read whitelist");
            original["language"]="17";original["gamepadmouse"]="false";original["unlockbitrate"]="true";
            string edited=Preferences.Edit(sample,original,false);
            Check(edited.Contains("width=1920\r\n")&&edited.EndsWith("[hosts]\r\n1\\hostname=fixture\r\n"),"preserve sections");
            Check(edited.Contains("language=17\r\n")&&!edited.Contains("language=3"),"update language");
            Check(Preferences.Edit(edited,original,false)==edited,"idempotent update");
            var round=Preferences.Defaults();
            Preferences.Edit(Preferences.Edit("",original,false),round,true);
            Check(Engine.Get(round,"unlockbitrate")=="true"&&Engine.Get(round,"gamepadmouse")=="false","new INI preferences");
            original["language"]="500";Reject(()=>Preferences.Edit(sample,original,false),"invalid enum value");
            Console.WriteLine("PASS: "+tests+" assertions, all "+flags.Count+" stream switches/values, four actions, no connection request.");
            Console.WriteLine(custom);
        }
    }
}
