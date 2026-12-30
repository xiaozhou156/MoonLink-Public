using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Json=System.Collections.Generic.Dictionary<string,object>;

namespace MoonLink {
// The bridge only exposes this small allowlist in the copy shipped next to MoonLink.
internal static class Preferences {
    static readonly string DirectoryPath=Path.Combine(Engine.Root,"Moonlight","Moonlight Game Streaming Project");
    static readonly string Ini=Path.Combine(DirectoryPath,"Moonlight.ini");
    static readonly string[] Keys={"connwarnings","confwarnings","richpresence","gamepadmouse","mdns","detectnetblocking","unlockbitrate","language","uidisplaymode"};
    internal static Json Defaults(){
        return Keys.ToDictionary(k=>k,k=>(object)(k=="language"||k=="uidisplaymode"?"0":k=="unlockbitrate"?"false":"true"));
    }
    static void Verify(){
        string here=Path.Combine(Engine.Root,"Moonlight");
        if(!String.Equals(Engine.Player(),Path.Combine(here,"MoonLinkCore.exe"),StringComparison.OrdinalIgnoreCase)||
           !File.Exists(Path.Combine(here,"portable.dat")))
            throw new InvalidOperationException("请检查便携内核与配置文件是否完整。");
        foreach(var path in new[]{here,DirectoryPath,Ini})
            if((Directory.Exists(path)||File.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidOperationException("为保护配置，请使用本机上的普通文件。");
    }
    static bool Allowed(string key,string value){
        int n;
        if(key=="language"||key=="uidisplaymode")return int.TryParse(value,out n)&&n>=0&&n<=(key=="language"?31:2)&&value==n.ToString();
        return Keys.Contains(key)&&(value=="true"||value=="false");
    }
    // Latin-1 maps bytes 1:1. No encoding conversion on comments, Qt values or other sections.
    static readonly Encoding Bytes=Encoding.GetEncoding(28591);
    static string Load(){
        if(!File.Exists(Ini))return "";
        if(new FileInfo(Ini).Length>16777216)throw new IOException("配置过大，已停止写入。");
        return Bytes.GetString(File.ReadAllBytes(Ini));
    }
    static readonly Regex General=new Regex(@"(?m)^\[General\][ \t]*\r?$");
    static readonly Regex Section=new Regex(@"(?m)^\[");
    static readonly Regex Entry=new Regex(@"(?m)^([A-Za-z]+)=([a-z0-9]+)(?=\r?$)");
    internal static string Edit(string content,Json prefs,bool read){
        string bom="";
        if(content.StartsWith("\u00ef\u00bb\u00bf",StringComparison.Ordinal)){bom=content.Substring(0,3);content=content.Substring(3);}
        string nl=content.Contains("\r\n")?"\r\n":"\n";
        if(content.Contains('\0')||General.Matches(content).Count>1)throw new IOException("配置格式无效，已保留原文件。");
        var start=General.Match(content);
        if(!start.Success){
            if(read)return content;
            if(content.Length>0)throw new IOException("未识别的配置格式，已保留原文件。");
            content="[General]"+nl;start=General.Match(content);
        }
        var offset=start.Index+start.Length;
        var end=Section.Match(content,offset);
        int last=end.Success?end.Index:content.Length;
        string body=content.Substring(offset,last-offset);
        var seen=new HashSet<string>();
        string result=Entry.Replace(body,m=>{
            string k=m.Groups[1].Value;
            if(!Keys.Contains(k))return m.Value;
            if(!seen.Add(k)||!Allowed(k,m.Groups[2].Value))throw new IOException("存在异常的偏好值，已停止写入。");
            if(read)prefs[k]=m.Groups[2].Value;
            return k+"="+Engine.Get(prefs,k);
        });
        if(read)return "";
        if(!result.EndsWith("\n"))result+=nl;
        foreach(string k in Keys){
            if(!Allowed(k,Engine.Get(prefs,k)))throw new ArgumentException("偏好设置无效。");
            if(!seen.Contains(k)){
                if(Regex.IsMatch(body,@"(?m)^\s*"+k+@"\s*="))throw new IOException("检测到重复配置，已停止写入。");
                result+=k+"="+Engine.Get(prefs,k)+nl;
            }
        }
        return bom+content.Substring(0,offset)+result+content.Substring(last);
    }
    internal static Json Read(){
        Verify();var p=Defaults();Edit(Load(),p,true);return p;
    }
    internal static bool Save(Json prefs,Json expected){
        Verify();
        foreach(var p in Process.GetProcessesByName("MoonLinkCore"))using(p){
            if(!p.HasExited)throw new InvalidOperationException("串流内核正在运行，请结束连接或等待设备刷新后再保存。");
        }
        Directory.CreateDirectory(DirectoryPath);
        string original=Load();
        var current=Defaults();Edit(original,current,true);
        if(Keys.Any(k=>Engine.Get(expected,k)!=Engine.Get(current,k)))throw new IOException("偏好已变化，请重新打开设置。");
        string newData=Edit(original,prefs,false);
        var temp=Path.Combine(DirectoryPath,"settings-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllBytes(temp,Bytes.GetBytes(newData));
            if(Load()!=original||File.Exists(Ini+".lock"))throw new IOException("内核正在更新配置，请稍后再试。");
            if(File.Exists(Ini))File.Replace(temp,Ini,null);else File.Move(temp,Ini);
        }finally{if(File.Exists(temp))File.Delete(temp);}
        return true;
    }
}
}
