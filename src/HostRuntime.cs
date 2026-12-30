// MoonLink. Engine lifetime and the per-user private Sunshine runtime.
// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
namespace MoonLink {
internal sealed class HostJob : IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Limits {
        public long processTime,jobTime;
        public uint flags;
        public UIntPtr minWorkingSet,maxWorkingSet;
        public uint activeProcesses;
        public UIntPtr affinity;
        public uint priority,scheduling;
        public ulong readOps,writeOps,otherOps,readBytes,writeBytes,otherBytes;
        public UIntPtr processMemory,jobMemory,peakProcessMemory,peakJobMemory;
    }
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateJobObject(IntPtr security,string name);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetInformationJobObject(SafeFileHandle h,int type,ref Limits info,int size);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool AssignProcessToJobObject(SafeFileHandle h,IntPtr process);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr child,string cls,string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr wp,IntPtr lp);
    readonly SafeFileHandle job;
    readonly Process child;
    int streams;
    readonly Action changed;
    volatile bool stopping;
    public bool Connected {get{return Volatile.Read(ref streams)>0;}}
    public volatile bool NoEncoder;
    public bool Running {get {return child!=null&&!child.HasExited;}}
    public HostJob(string dir,Action reportChange=null){
        changed=reportChange;
        job=CreateJobObject(IntPtr.Zero,null);
        var limits=new Limits{flags=0x2000}; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if(job.IsInvalid||!SetInformationJobObject(job,9,ref limits,Marshal.SizeOf(limits))){
            job.Dispose();throw new IOException("无法创建受月桥管理的主机进程。");
        }
        var info=new ProcessStartInfo(Path.Combine(dir,"sunshine.exe"),@"config/sunshine.conf"){
            WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        child=new Process{StartInfo=info};
        child.OutputDataReceived+=Log;
        child.ErrorDataReceived+=Log;
        try{
            if(!child.Start())throw new IOException("无法启动内置 Sunshine。");
            if(!AssignProcessToJobObject(job,child.Handle)){
                if(!child.HasExited)child.Kill();
                throw new IOException("系统无法在退出月桥时同步关闭串流服务。");
            }
            child.BeginOutputReadLine();
            child.BeginErrorReadLine();
        }catch {job.Dispose();child.Dispose();throw;}
    }
    void Log(object sender,DataReceivedEventArgs e){
        var v=e.Data;
        if(v==null)return;
        // Never hide the local sharing indication while a second connection is active.
        if(v.EndsWith(": Info: CLIENT CONNECTED",StringComparison.Ordinal)){
            Interlocked.Increment(ref streams);
            if(changed!=null)changed();
        }
        if(v.EndsWith(": Info: CLIENT DISCONNECTED",StringComparison.Ordinal)&&Volatile.Read(ref streams)>0){
            Interlocked.Decrement(ref streams);
            if(changed!=null)changed();
        }
        if(v.Contains("Video failed to find working encoder")||v.Contains("Unable to find display or encoder"))NoEncoder=true;
    }
    public bool RequestStop(){
        if(stopping)return true;
        try{
            if(child.HasExited)return false;
            IntPtr hwnd=IntPtr.Zero;
            // Ask only our own Sunshine session monitor to run its shutdown handler.
            while((hwnd=FindWindowEx(IntPtr.Zero,hwnd,"SunshineSessionMonitorClass",null))!=IntPtr.Zero){
                uint pid;GetWindowThreadProcessId(hwnd,out pid);
                if(pid==(uint)child.Id)return stopping=PostMessage(hwnd,0x16,(IntPtr)1,IntPtr.Zero);
            }
        }catch(InvalidOperationException){}
        return false;
    }
    public void Dispose(){
        try{
            if(RequestStop())child.WaitForExit(4000);
        }catch(InvalidOperationException){}
        finally{
            job.Dispose();
            try{child.WaitForExit(1300);}catch(InvalidOperationException){}
            child.Dispose();Interlocked.Exchange(ref streams,0);
        }
    }
}
internal static class HostRuntime {
    public const string HostVersion="2026.914.233613";
#if HOST_FIXTURE
    public static readonly string Base=Path.Combine(Engine.Root,"isolated-host");
    public const int Port=53689;
#else
    public static readonly string Base=Path.Combine(Engine.Data,"Host");
    public const int Port=47989;
#endif
    public static readonly string Config=Path.Combine(Base,"config");
    public static readonly string Cert=Path.Combine(Config,"credentials","host.pem");
    public static readonly string UserFile=Path.Combine(Config,"host-admin.json");
    public static readonly string KeyFile=Path.Combine(Config,"manager.dat");
    public static readonly string Apps=Path.Combine(Config,"apps.json");
    public static readonly string ConfigFile=Path.Combine(Config,"sunshine.conf");
    public static readonly string Binary=Path.Combine(Base,"sunshine.exe");
    public static readonly string HostDll=Path.Combine(Base,"zlib1.dll");
    static void LocalOnly(string p){
        if((Directory.Exists(p)||File.Exists(p))&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("本机串流目录需要使用普通文件夹。");
    }
    public static void AtomicWrite(string path,byte[] data){
        LocalOnly(path);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                f.Write(data,0,data.Length);f.Flush(true);
            }
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static string Hash(string p){
        using(var file=File.OpenRead(p))using(var hash=SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(file)).Replace("-","");
    }
    static bool Valid(){
        return File.Exists(Binary)&&File.Exists(HostDll)&&
            Hash(Binary)=="8E2C4627318432B67520A9DE7CFD8AC089068A2873CCF8443756733A1AF7D571"&&
            Hash(HostDll)=="11CD91171765CD65F1C3362E3DF67E5F5A618A6B88C8CDEC899B802EAF1C7B0D"&&
            Directory.Exists(Path.Combine(Base,@"assets\shaders\directx"));
    }
    public static void Prepare(){
        foreach(var p in new[]{Directory.GetParent(Base).FullName,Base,Config,Path.Combine(Config,"credentials")}){
            LocalOnly(p);Directory.CreateDirectory(p);
        }
        foreach(var p in new[]{Binary,HostDll,Cert,KeyFile,UserFile,Apps,ConfigFile,Path.Combine(Config,"state.json"),Path.Combine(Config,"credentials","host.key"),Path.Combine(Config,"sunshine.log")})LocalOnly(p);
        if(Valid())return;
        using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Sunshine.zip")){
            if(resource==null)throw new IOException("缺少串流组件，请使用月桥完整安装包。");
            using(var archive=new ZipArchive(resource,ZipArchiveMode.Read)){
                foreach(var item in archive.Entries){
                    string rel=item.FullName.Replace('/','\\');
                    if(rel!="sunshine.exe"&&rel!="zlib1.dll"&&!rel.StartsWith("assets\\",StringComparison.Ordinal))throw new IOException("主机组件路径异常。");
                    string path=Path.GetFullPath(Path.Combine(Base,rel));
                    if(!path.StartsWith(Base+"\\",StringComparison.OrdinalIgnoreCase)||item.Length>85000000)throw new IOException("主机组件不完整。");
                    var directory=Path.GetDirectoryName(path);
                    for(var p=directory;p!=Base;p=Path.GetDirectoryName(p))LocalOnly(p);
                    Directory.CreateDirectory(directory);LocalOnly(path);
                    var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try{
                        using(var input=item.Open())using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            input.CopyTo(output);
                        if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
                    }finally{if(File.Exists(temp))File.Delete(temp);}
                }
            }
        }
        if(!Valid())throw new IOException("串流组件完整性验证失败，未启动。");
    }
    // The web management credential is never passed to the command line or to JavaScript.
    public static string Secret(){
        if(File.Exists(KeyFile)){
            try{
                string value=Encoding.ASCII.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyFile),null,DataProtectionScope.CurrentUser));
                if(value.Length==44)return value;
            }catch(CryptographicException){}
            throw new IOException("无法打开本机的受保护凭据。请使用原来的 Windows 用户登录。");
        }
        if(File.Exists(UserFile))throw new IOException("本机主机凭据不完整，已停止共享。");
        var bytes=new byte[32];
        using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
        var secret=Convert.ToBase64String(bytes);
        Array.Clear(bytes,0,bytes.Length);
        AtomicWrite(KeyFile,ProtectedData.Protect(Encoding.ASCII.GetBytes(secret),null,DataProtectionScope.CurrentUser));
        return secret;
    }
    public static bool Bound(string address){
        IPAddress local;
        if(!IPAddress.TryParse(address,out local))return false;
#if HOST_FIXTURE
        return local.Equals(IPAddress.Loopback);
#else
        var b=local.GetAddressBytes();
        return b.Length==4&&b[0]==100&&b[1]>=64&&b[1]<=127&&
           NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up&&
            (n.Name.IndexOf("Tailscale",StringComparison.OrdinalIgnoreCase)>=0||n.Description.IndexOf("Tailscale",StringComparison.OrdinalIgnoreCase)>=0)&&
            n.GetIPProperties().UnicastAddresses.Any(u=>u.Address.Equals(local)));
#endif
    }
    public static void Configure(string address,bool input,bool sound,bool extras=false){
        bool local=address=="127.0.0.1";
        if(!local&&!Bound(address))throw new IOException("Tailscale 地址不可用，已阻止启动。");
        if(address.IndexOfAny(new[]{'\r','\n'})>=0)throw new IOException("地址格式无效。");
        string apps="{\"env\":{},\"apps\":[{\"name\":\"Desktop\",\"image-path\":\"desktop.png\"}]}";
        AtomicWrite(Apps,Encoding.UTF8.GetBytes(apps));
#if HOST_FIXTURE
        input=false;sound=false;extras=false;
#endif
        string allowed=input?"enabled":"disabled";
        string extended=input&&extras?"enabled":"disabled";
        var cfg=new[]{
            "bind_address = "+address, "port = "+Port, "address_family = ipv4",
            "origin_web_ui_allowed = "+(local?"pc":"lan"),
            "upnp = disabled","system_tray = disabled","locale = zh",
            "sunshine_name = "+Environment.MachineName,
            "file_apps = apps.json","file_state = state.json","credentials_file = host-admin.json",
            "cert = credentials/host.pem","pkey = credentials/host.key",
            "install_steam_audio_drivers = disabled","dd_configuration_option = disabled",
            "nvenc_latency_over_power = disabled","nvenc_opengl_vulkan_on_dxgi = disabled",
            "keyboard = "+allowed,"mouse = "+allowed,"controller = "+extended,
            "native_pen_touch = "+extended,"stream_audio = "+(sound?"enabled":"disabled"),
            "lan_encryption_mode = 1","wan_encryption_mode = 2", "min_log_level = 2"
        };
        AtomicWrite(ConfigFile, Encoding.UTF8.GetBytes(String.Join("\n",cfg)+"\n"));
    }
    public static void CheckAvailable(string address){
        IPAddress addr=IPAddress.Parse(address);
        var service=IPGlobalProperties.GetIPGlobalProperties();
        Func<IPEndPoint,bool> matches=p=>p.Address.Equals(addr)||p.Address.Equals(IPAddress.Any)||p.Address.Equals(IPAddress.IPv6Any);
        var tcp=new[]{Port-5,Port,Port+1,Port+21};
        var udp=new[]{Port+9,Port+10,Port+11,Port+13,Port+21};
        var busy=service.GetActiveTcpListeners().FirstOrDefault(x=>matches(x)&&tcp.Contains(x.Port))??
                 service.GetActiveUdpListeners().FirstOrDefault(x=>matches(x)&&udp.Contains(x.Port));
        if(busy!=null)throw new IOException("端口 "+busy.Port+" 已被占用。请先退出占用该端口的串流服务。");
    }
}
}
