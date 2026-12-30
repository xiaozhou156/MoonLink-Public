#!/usr/bin/env python3
"""Overlay MoonLink onto a clean, pinned Moonlight Android checkout."""
import argparse,shutil,subprocess,re
from pathlib import Path
from bundle import base,bundle
OVER=base/'android'
REV='b48494cb96bff23d8886c4775cc4f39a1075495d'
ABIS=['arm64-v8a','x86_64','armeabi-v7a']
def read(p):return p.read_text(encoding='utf-8')
def put(p,s):
    p.parent.mkdir(exist_ok=True,parents=True)
    value=s.encode('utf-8') if isinstance(s,str) else s
    if not p.is_file() or p.read_bytes()!=value:p.write_bytes(value)
def replace(s,a,b,count=1):
    if s.count(a)!=count:raise ValueError('Upstream changed: '+a[:72])
    return s.replace(a,b)
def section(s,begin,end,body):
    if s.count(begin)!=1:raise ValueError('Missing upstream method: '+begin[:65])
    a=s.index(begin);b=s.index(end,a)
    return s[:a]+body+s[b:]
def writeIcons(res):
    put(res/'mipmap-anydpi-v26/ml_launcher.xml','''<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">
    <background android:drawable="@drawable/ml_background"/><foreground android:drawable="@drawable/ml_symbol"/>
</adaptive-icon>''')
    put(res/'drawable/ml_background.xml','''<shape xmlns:android="http://schemas.android.com/apk/res/android" android:shape="rectangle">
    <gradient android:angle="315" android:startColor="#69B8FF" android:centerColor="#4178FC" android:endColor="#383AE6"/>
</shape>''')
    put(res/'drawable/ml_symbol.xml','''<vector xmlns:android="http://schemas.android.com/apk/res/android" android:width="108dp" android:height="108dp" android:viewportWidth="108" android:viewportHeight="108">
    <path android:fillColor="#FFFFFFFF" android:pathData="M57,29 A25,25 0 1,0 77,64 A23,23 0 0,1 57,29 Z M70,27 Q71,39 83,41 Q71,43 70,55 Q68,43 56,41 Q68,39 70,27 Z"/>
</vector>''')
    for name,path in dict(collapse='M5,15L12,8L19,15',keyboard='M4,5H20Q22,5 22,7V17Q22,19 20,19H4Q2,19 2,17V7Q2,5 4,5 M6,9H6.1M10,9H10.1M14,9H14.1M18,9H18.1M6,12H6.1M10,12H10.1M14,12H14.1M18,12H18.1M8,15H16',mouse='M5,9A7,7 0,0 1,19 9V15A7,7 0,0 1,5 15ZM12,6V10',chart='M2,13H7L10,4L14,20L17,10L19,13H22',exit='M7,5A9,9 0,1 0,17 5M12,2V11').items():
        color='#FFB1B5' if name=='exit' else '#ECF1FF'
        put(res/('drawable/ml_'+name+'.xml'),f'''<vector xmlns:android="http://schemas.android.com/apk/res/android" android:width="18dp" android:height="18dp" android:viewportWidth="24" android:viewportHeight="24">
    <path android:strokeColor="{color}" android:strokeWidth="1.9" android:strokeLineCap="round" android:strokeLineJoin="round" android:fillColor="#00000000" android:pathData="{path}"/>
</vector>''')

def gradle(s,abis,fixture):
    s=replace(s,'minSdk 21',"minSdk 26\n        ndk { abiFilters "+','.join(repr(a) for a in abis)+" }")
    s=replace(s,'versionName "12.2"','versionName "0.7.1"')
    s=replace(s,'versionCode = 315','versionCode = 701')
    s=replace(s,'applicationId "com.limelight"','applicationId "io.moonlink.personal'+('.lab' if fixture else '')+'"')
    s=replace(s,'applicationId "com.limelight.root"','applicationId "io.moonlink.unused"')
    # Independent app ID. Never claim the upstream project's identity.
    s=section(s,'            // To whomever is releasing/using','            minifyEnabled true',
              '            resValue "string", "app_label", "月桥远程"\n            resValue "string", "app_label_root", "月桥远程"\n\n')
    s=s.replace('Moonlight (Debug)','月桥远程 · 测试').replace('Moonlight (Root Debug)','月桥远程 · 测试')
    return s+"""
androidComponents {
    beforeVariants(selector().withFlavor(new kotlin.Pair("root","root"))) { variant -> variant.enable = false }
}
"""
def game(s):
    s=replace(s,'        setContentView(R.layout.activity_game);','        getWindow().setBackgroundDrawable(new android.graphics.drawable.ColorDrawable(android.graphics.Color.BLACK));\n        setContentView(R.layout.activity_game);')
    s=section(s,'        // Start the spinner','        // Read the stream preferences','')
    s=replace(s,'prefConfig = PreferenceConfiguration.readPreferences(this);','prefConfig = PreferenceConfiguration.readPreferences(this);\n        MoonHud.configure(prefConfig, getIntent());')
    s=section(s,'        // Warn the user if they\'re on a metered connection','        WifiManager wifiMgr =','        ConnectivityManager connMgr = (ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE);\n')
    s=replace(s,'.setMaxPacketSize(1392)','.setMaxPacketSize(1024)')
    s=replace(s,'.setRemoteConfiguration(StreamConfiguration.STREAM_CFG_AUTO) // NvConnection will perform LAN and VPN detection','.setRemoteConfiguration(StreamConfiguration.STREAM_CFG_LOCAL) // The authenticated tunnel handles routing.')
    s=section(s,'        // Initialize touch contexts','        if (prefConfig.onscreenController)', '        moonMouse();\n        moonHud=new MoonHud(this,prefConfig,performanceOverlayView);\n')
    s=section(s,'            // If we can\'t find an AVC decoder','            return;','            finish();\n')
    s=replace(s,'        super.onDestroy();','        if (moonHud!=null) moonHud.close();\n        super.onDestroy();')
    s=section(s,'        LimeLog.info("Toggling keyboard overlay");','    private byte getLiTouchTypeFromEvent','        if (moonHud!=null) moonHud.toggleKeyboard();\n    }\n\n')
    s=section(s,'    public void stageFailed(', '    public void connectionStatusUpdate(','''    public void stageFailed(final String stage,final int flags,final int errorCode) {
        runOnUiThread(()->{ if(!isFinishing()&&!isDestroyed()){setResult(RESULT_CANCELED);finish();} });
    }

    @Override
    public void connectionTerminated(final int errorCode) {
        runOnUiThread(()->{ if(!isFinishing()&&!isDestroyed()&&!displayedFailureDialog){
            setResult(errorCode==0?RESULT_OK:RESULT_CANCELED);finish();
        }});
    }

    @Override
''')
    s=replace(s,'                connected = true;','                connected = true;\n                if (moonHud!=null) moonHud.connected();')
    s=section(s,'        // Report this shortcut being used','    public void displayMessage(', '    }\n\n    @Override\n')
    s=replace(s,'performanceOverlayView.setText(text);','if (moonHud!=null) moonHud.update(text);')
    s=s.replace('No HEVC decoder found','手机不支持 HEVC，正在尝试其他编码').replace('No AV1 decoder found','手机不支持 AV1，正在尝试其他编码')
    return s[:s.rindex('}')]+read(OVER/'GameControls.inc')+'\n}\n'
def http(s):
    s=replace(s,'public class NvHTTP {','''public class NvHTTP {
    private String moonName = "MoonLink";
    public void setMoonLinkSession(String sid) {
        if(sid==null||!sid.matches("[0-9a-f]{32}")) throw new IllegalArgumentException("Missing session");
        moonName="MoonLink-"+sid;
    }''')
    s=replace(s,'"devicename=roth&','"devicename="+moonName+"&',2)
    s=replace(s,'.readTimeout(0, TimeUnit.MILLISECONDS)','.readTimeout(18000, TimeUnit.MILLISECONDS)')
    s=replace(s,'private static boolean verbose = BuildConfig.DEBUG;', 'private static boolean verbose = false;')
    return s

def decoder(s):
    return section(s,'                long rttInfo = MoonBridge.getEstimatedRttInfo();','                perfListener.onPerfUpdate(sb.toString());','''                StringBuilder sb=new StringBuilder();
                String format=(videoFormat & MoonBridge.VIDEO_FORMAT_MASK_H264)!=0?"H.264":
                    ((videoFormat & MoonBridge.VIDEO_FORMAT_MASK_H265)!=0?"HEVC":"AV1");
                sb.append(String.format(java.util.Locale.ROOT,"%d × %d   %s   %.1f FPS\\n解码 %.1f ms   丢帧 %.1f%%",
                    initialWidth,initialHeight,format,(double)fps.renderedFps,
                    Float.isFinite(decodeTimeMs)?decodeTimeMs:0.0f,
                    100.0*lastTwo.framesLost/Math.max(1,lastTwo.totalFrames)));
''')

def main():
    p=argparse.ArgumentParser()
    p.add_argument('--upstream',type=Path,required=True)
    p.add_argument('--dest',type=Path,required=True)
    p.add_argument('--net',type=Path,default=base/'out/net')
    p.add_argument('--profile',type=Path,required=True)
    p.add_argument('--abis',nargs='+',choices=ABIS,default=ABIS)
    p.add_argument('--fixture',action='store_true')
    args=p.parse_args()
    src=args.upstream.resolve()
    out=args.dest.resolve()
    if out==src or src in out.parents or out in src.parents:raise SystemExit('Use a dedicated output tree')
    if (src/'.git').exists():
        head=subprocess.check_output(['git','rev-parse','HEAD'],cwd=src,text=True).strip()
        if head!=REV:raise SystemExit('Unexpected android commit '+head)
    if not (src/'app/src/main/jni/moonlight-core/moonlight-common-c/src/Limelight.h').is_file():raise SystemExit('Checkout submodules first')
    cfg=args.profile.read_text(encoding='utf-8-sig').strip()
    if not re.fullmatch(r'moonlink(?:\+https)?://[0-9.]{7,15}:[0-9]{1,5}#[A-Za-z0-9_-]{180,1420}',cfg):raise SystemExit('Invalid public profile')
    marker=out/'.moonlink-android'
    if not marker.is_file():
        if out.exists() and any(out.iterdir()):raise SystemExit('Output folder is not empty')
        shutil.copytree(src,out,ignore=shutil.ignore_patterns('.git','.gradle','.idea','.cxx','build','local.properties','.github'),dirs_exist_ok=True)
        put(marker,REV)
    app=out/'app';main=app/'src/main';res=main/'res';java=main/'java/com/limelight'
    put(app/'build.gradle',gradle(read(src/'app/build.gradle'),args.abis,args.fixture))
    put(app/'proguard-rules.pro',read(src/'app/proguard-rules.pro')+'''
-keep class com.limelight.MoonNet { *; }
-keepclassmembers class * { @android.webkit.JavascriptInterface <methods>; }
''')
    for filename,transform in [('Game.java',game),('nvstream/http/NvHTTP.java',http),('binding/video/MediaCodecDecoderRenderer.java',decoder)]:
        put(java/filename,transform(read(src/(java/filename).relative_to(out))))
    pref=Path('preferences/PreferenceConfiguration.java')
    put(java/pref,replace(read(src/(java/pref).relative_to(out)),'public boolean enablePerfOverlay;','public volatile boolean enablePerfOverlay;'))
    put(main/'AndroidManifest.xml',read(OVER/'AndroidManifest.xml'))
    put(res/'values/moon_styles.xml',read(OVER/'moon_styles.xml'))
    put(res/'xml/network_security_config.xml',read(OVER/'network_security_config.xml'))
    writeIcons(res)
    for source in OVER.glob('*.java'):
        contents=read(source)
        if args.fixture and source.name=='MoonHome.java':
            if not cfg.startswith('moonlink://127.0.0.1:'):raise ValueError('Fixture requires a local hub')
            contents=contents.replace('47989','53689').replace('47984','53684').replace('!"127.0.0.1".equals(event.optString','!"127.0.0.1:53689".equals(event.optString')
        put(java/source.name,contents)
    for abi in args.abis:
        lib=Path(abi)/'libmoonnet.so'
        put(main/'jniLibs'/lib,(args.net/lib).read_bytes())
    put(main/'assets/moon.html',bundle())
    put(main/'assets/MoonLink.network',cfg)
    print('Prepared '+str(out)+' for '+','.join(args.abis))
if __name__=='__main__':main()
