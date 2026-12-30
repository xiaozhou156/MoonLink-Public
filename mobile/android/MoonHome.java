// SPDX-License-Identifier: GPL-3.0-or-later
package com.limelight;

import android.app.Activity;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.util.Base64;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.webkit.JavascriptInterface;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;

import com.limelight.binding.PlatformBinding;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.NvApp;
import com.limelight.nvstream.http.NvHTTP;
import com.limelight.nvstream.http.PairingManager;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import java.util.Arrays;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import org.json.JSONObject;

public final class MoonHome extends Activity {
    private static final int PLAY=71;
    private static final String PAGE="file:///android_asset/moon.html";
    private static final ExecutorService engine=Executors.newSingleThreadExecutor();
    private final ExecutorService pairs=Executors.newSingleThreadExecutor();
    private final Handler main=new Handler(Looper.getMainLooper());
    private FrameLayout root;
    private WebView web;
    private SharedPreferences prefs;
    private String myName;
    private volatile long token,epoch;
    private boolean loaded,paused,visible,inGame;
    private volatile Session session;
    private static volatile MoonHome owner;
    private static final class Session {
        final long token;
        final String peer,name;
        final JSONObject options;
        volatile String sid="",route="";
        volatile boolean launched,playing;
        Session(long token,String peer,String name,JSONObject options) {
            this.token=token;this.peer=peer;this.name=name;this.options=options;
        }
    }
    private final java.util.HashMap<String,String> available=new java.util.HashMap<>();

    private static byte[] utf(String s){return s.getBytes(StandardCharsets.UTF_8);}
    private static JSONObject obj(Object... pairs){
        JSONObject o=new JSONObject();
        try{for(int i=0;i<pairs.length;i+=2)o.put((String)pairs[i],pairs[i+1]);}
        catch(Exception invalid){throw new IllegalArgumentException(invalid);}
        return o;
    }
    private byte[] asset(String name) throws Exception {
        try(InputStream f=getAssets().open(name);ByteArrayOutputStream out=new ByteArrayOutputStream()){
            byte[] b=new byte[2048];int n;
            while((n=f.read(b))!=-1){
                if(out.size()+n>1600)throw new IllegalArgumentException("Invalid profile");
                out.write(b,0,n);
            }
            return utf(out.toString("UTF-8").trim());
        }
    }
    private void theme(boolean dark){
        int color=Color.parseColor(dark?"#1c1d1f":"#f4f6f9");
        root.setBackgroundColor(color);
        web.setBackgroundColor(color);
        getWindow().setStatusBarColor(color);
        getWindow().setNavigationBarColor(Color.parseColor(dark?"#252628":"#ffffff"));
        if(Build.VERSION.SDK_INT>=30) {
            WindowInsetsController c=getWindow().getInsetsController();
            int mask=WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS|WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
            if(c!=null)c.setSystemBarsAppearance(dark?0:mask,mask);
        }else{
            getWindow().getDecorView().setSystemUiVisibility(dark?0:View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR|View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        }
    }
    @Override protected void onCreate(Bundle state){
        super.onCreate(state);
        owner=this;
        prefs=getSharedPreferences("MoonLink",MODE_PRIVATE);
        myName=prefs.getString("deviceName",Build.MODEL==null?"Android 手机":Build.MODEL);
        if(myName.length()>40)myName="Android 手机";
        root=new FrameLayout(this);
        web=new WebView(this);
        root.addView(web,new FrameLayout.LayoutParams(-1,-1));
        setContentView(root);
        if(Build.VERSION.SDK_INT>=30)getWindow().setDecorFitsSystemWindows(false);
        root.setOnApplyWindowInsetsListener((v,w)->{
            if(Build.VERSION.SDK_INT>=30){
                android.graphics.Insets inset=w.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout()|WindowInsets.Type.ime());
                v.setPadding(inset.left,inset.top,inset.right,inset.bottom);
                return WindowInsets.CONSUMED;
            }
            return w;
        });
        theme((getResources().getConfiguration().uiMode&48)==32);
        WebSettings s=web.getSettings();
        s.setJavaScriptEnabled(true);s.setAllowFileAccess(false);s.setAllowContentAccess(false);
        s.setAllowFileAccessFromFileURLs(false);s.setAllowUniversalAccessFromFileURLs(false);
        s.setBlockNetworkLoads(true);s.setSupportMultipleWindows(false);
        s.setDomStorageEnabled(false);s.setGeolocationEnabled(false);
        s.setTextZoom(100);
        if(Build.VERSION.SDK_INT>=33)s.setAlgorithmicDarkeningAllowed(false);
        web.setWebViewClient(new WebViewClient(){
            @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r){return true;}
            @Override public boolean shouldOverrideUrlLoading(WebView v,String url){return true;}
        });
        web.addJavascriptInterface(new LocalPage(),"MoonLink");
        web.loadUrl(PAGE);
    }
    private final class LocalPage {
        @JavascriptInterface public void postMessage(String data){
            if(data==null||data.length()>24576)return;
            main.post(()->{
                if(isDestroyed()||!PAGE.equals(web.getUrl()))return;
                try{handle(new JSONObject(data));}catch(Exception invalid){emit(obj("kind","error","code","device"));}
            });
        }
    }
    private void emit(JSONObject o){
        if(!loaded||isDestroyed()||isFinishing())return;
        // JSON is data even when a device name contains script delimiters.
        String js=JSONObject.quote(o.toString()).replace("\u2028","\\u2028").replace("\u2029","\\u2029");
        web.evaluateJavascript("window.mobileReceive&&window.mobileReceive(JSON.parse("+js+"))",null);
    }
    private void handle(JSONObject m)throws Exception{
        String action=m.getString("kind");
        switch(action){
        case "theme":theme(m.optBoolean("dark"));break;
        case "ready":
            if(loaded)return;
            loaded=true;
            JSONObject ui;
            try{ui=new JSONObject(prefs.getString("ui","{}"));}catch(Exception invalid){ui=new JSONObject();}
            emit(obj("kind","init","os","Android","version",BuildConfig.VERSION_NAME,"name",myName,"prefs",ui));
            if(visible)startNet();break;
        case "save":
            JSONObject value=m.getJSONObject("prefs");
            prefs.edit().putString("ui",value.toString()).apply();break;
        case "requestJoin":
            if(token!=0)MoonNet.send(token,utf("{\"kind\":\"requestJoin\"}"));break;
        case "retry":
            if(session==null)startNet();break;
        case "rename":
            String text=m.getString("name").trim().replaceAll("[\\p{Cntrl}\\u202a-\\u202e\\u2066-\\u2069]","");
            if(session!=null||text.isEmpty()||text.length()>32)return;
            myName=text;prefs.edit().putString("deviceName",text).apply();startNet();break;
        case "forget":
            String target=m.optString("peer","");
            if(session==null&&available.containsKey(target))prefs.edit().remove("host."+target).apply();break;
        case "connect":
            String who=m.optString("peer","");
            if(token==0||!available.containsKey(who)||session!=null||!visible){
                emit(obj("kind","notReady","peer",who));return;
            }
            JSONObject opts=m.getJSONObject("settings");
            Session c=new Session(token,who,available.get(who),opts);
            session=c;
            boolean known=prefs.contains("host."+who);
            if(!command(c,"connect","peer",who,"known",known,"policy",opts.optString("path","auto")))fail(c,"failed");
            break;
        case "stop":end();break;
        }
    }

    private boolean command(Session c,String kind,Object... args){
        if(c==null||c!=session||c.token!=token)return false;
        JSONObject payload=obj(args);
        try{payload.put("kind",kind);}catch(Exception e){return false;}
        return MoonNet.send(c.token,utf(payload.toString()));
    }
    private void startNet(){
        if(session!=null||isDestroyed()||!visible)return;
        final long generation=++epoch,old=token;
        token=0;available.clear();
        emit(obj("kind","starting"));
        final String display=myName;
        engine.execute(()->{
            if(old!=0)MoonNet.stop(old);
            if(generation!=epoch)return;
            byte[] seed=null;String error="device";
            try{
                seed=MoonNet.key(getApplicationContext());
                error="config";
                long handle=MoonNet.start(seed,asset("MoonLink.network"),utf(display));
                if(handle==0)throw new IllegalStateException("Invalid network");
                main.post(()->{
                    if(generation!=epoch){engine.execute(()->MoonNet.stop(handle));return;}
                    token=handle;
                    new Thread(()->read(handle,generation),"MoonLink.Events").start();
                });
            }catch(Exception e){
                final String what=error;
                main.post(()->{if(generation==epoch)emit(obj("kind",what));});
            }finally{if(seed!=null)Arrays.fill(seed,(byte)0);}
        });
    }
    private void read(long handle,long generation){
        while(token==handle&&generation==epoch){
            byte[] data=MoonNet.next(handle);
            if(data==null)continue;
            try{
                JSONObject event=new JSONObject(new String(data,StandardCharsets.UTF_8));
                main.post(()->{if(generation==epoch&&token==handle)route(event);});
            }catch(Exception bad){/* ignore invalid frames */}
        }
    }
    private void route(JSONObject event){
        String kind=event.optString("kind"),sid=event.optString("sid","");
        if(kind.equals("roster")){
            available.clear();
            org.json.JSONArray a=event.optJSONArray("peers");
            for(int i=0;a!=null&&i<a.length();i++){
                JSONObject d=a.optJSONObject(i);if(d==null)continue;
                String peer=d.optString("id");
                if(peer.matches("[0-9a-f]{64}")&&d.optBoolean("ready")&&d.optBoolean("online"))
                    available.put(peer,d.optString("name","Windows"));
            }
            emit(event);return;
        }
        if(kind.matches("identity|unregistered|pending|rejected|offline|saveFailed|memberLimit|duplicate")){
            if(!kind.matches("identity|saveFailed|memberLimit"))available.clear();
            if(kind.matches("offline|unregistered|rejected|duplicate")&&session!=null)fail(session,"closed");
            emit(event);return;
        }
        Session c=session;
        if(c==null||!c.peer.equals(event.optString("peer")))return;
        if(kind.equals("asking")&&c.sid.isEmpty()&&sid.matches("[0-9a-f]{32}"))c.sid=sid;
        if(!sid.isEmpty()&&!sid.equals(c.sid))return;
        switch(kind){
        case "up":
            if(!"127.0.0.1".equals(event.optString("ip"))||c.sid.isEmpty()){fail(c,"failed");return;}
            c.route=event.optString("route");
            emit(event);pairs.execute(()->launch(c,event.optBoolean("known",false)));return;
        case "path":
            c.route=event.optString("route",c.route);
            MoonHud.path(c.sid,c.route,event.optLong("rtt"));return;
        case "denied":case "busy":case "notReady":case "closed":case "timeout":case "failed":
            fail(c,kind);return;
        default:emit(event);
        }
    }
    private void end(){
        Session c=session;
        if(c==null)return;
        command(c,"stop","sid",c.sid);session=null;
        if(c.launched)MoonHud.abort(c.sid);
    }
    private void fail(Session c,String reason){
        if(c==null||c!=session)return;
        end();emit(obj("kind","error","code",reason,"peer",c.peer));
    }
    private void stage(Session c,String kind){
        main.post(()->{if(session==c)emit(obj("kind",kind,"peer",c.peer));});
    }
    private void launch(Session c,boolean known){
        String reason=known?"changed":"pairing";
        if(c!=session)return;
        try{
            String key="host."+c.peer;
            X509Certificate cert=null;
            if(known){
                byte[] der=Base64.decode(prefs.getString(key,""),Base64.NO_WRAP);
                cert=(X509Certificate)CertificateFactory.getInstance("X.509").generateCertificate(new ByteArrayInputStream(der));
            }
            NvHTTP http=new NvHTTP(new ComputerDetails.AddressTuple("127.0.0.1",47989),47984,
                    "0123456789ABCDEF",cert,PlatformBinding.getCryptoProvider(getApplicationContext()));
            String info=http.getServerInfo(true);
            if(c!=session)return;
            if(!known){
                stage(c,"pairing");
                String pin=PairingManager.generatePinString();
                http.setMoonLinkSession(c.sid);
                PairingManager pm=http.getPairingManager();
                if(!command(c,"pair","sid",c.sid,"pin",pin))return;
                if(pm.pair(info,pin)!=PairingManager.PairState.PAIRED||pm.getPairedCert()==null)
                    throw new IllegalStateException("Verification failed");
                cert=pm.getPairedCert();
                if(c!=session)return;
                prefs.edit().putString(key,Base64.encodeToString(cert.getEncoded(),Base64.NO_WRAP)).apply();
                info=http.getServerInfo(true);
            }
            if(http.getPairState(info)!=PairingManager.PairState.PAIRED)throw new IllegalStateException("Not paired");
            reason="desktop";
            NvApp desktop=http.getAppByName("Desktop");
            if(desktop==null||desktop.getAppId()<=0)throw new IllegalStateException("No desktop");
            if(http.getCurrentGame(info)!=0&&http.getCurrentGame(info)!=desktop.getAppId()){
                main.post(()->fail(c,"appBusy"));return;
            }
            Intent i=new Intent(this,Game.class);
            i.putExtra(Game.EXTRA_HOST,"127.0.0.1").putExtra(Game.EXTRA_PORT,47989)
              .putExtra(Game.EXTRA_HTTPS_PORT,47984).putExtra(Game.EXTRA_APP_ID,desktop.getAppId())
              .putExtra(Game.EXTRA_APP_NAME,desktop.getAppName()).putExtra(Game.EXTRA_APP_HDR,false)
              .putExtra(Game.EXTRA_UNIQUEID,"0123456789ABCDEF").putExtra(Game.EXTRA_PC_NAME,c.name)
              .putExtra(Game.EXTRA_PC_UUID,c.peer).putExtra(Game.EXTRA_SERVER_CERT,cert.getEncoded())
              .putExtra("moon.sid",c.sid).putExtra("moon.options",c.options.toString());
            main.post(()->{
                if(session!=c||!visible||isDestroyed())return;
                emit(obj("kind","launching","peer",c.peer));
                i.putExtra("moon.route",c.route);
                try{
                    c.launched=true;inGame=true;startActivityForResult(i,PLAY);
                }catch(Exception e){inGame=false;fail(c,"stream");}
            });
        }catch(Exception e){
            final String code=reason;
            main.post(()->fail(c,code));
        }
    }
    static boolean active(String sid){
        MoonHome h=owner; Session c=h==null?null:h.session;
        return c!=null&&c.launched&&c.sid.equals(sid);
    }
    static void playing(String sid){
        MoonHome h=owner;
        if(h!=null)h.main.post(()->{
            Session c=h.session;
            if(c==null||!c.sid.equals(sid))return;
            c.playing=true;h.emit(obj("kind","playing","peer",c.peer));
        });
    }
    @Override protected void onActivityResult(int req,int result,Intent data){
        super.onActivityResult(req,result,data);
        if(req!=PLAY)return;
        inGame=false;
        Session c=session;
        if(c!=null){
            c.launched=false;
            if(result!=RESULT_OK){fail(c,"stream");return;}
            end();emit(obj("kind","finished","peer",c.peer));
        }
    }
    private void retire(){
        ++epoch;long old=token;token=0;
        if(old!=0)engine.execute(()->MoonNet.stop(old));
    }
    @Override protected void onStart(){
        super.onStart();visible=true;
        if(loaded&&paused&&!inGame){paused=false;startNet();}
    }
    @Override protected void onStop(){
        visible=false;
        if(!inGame){
            if(session!=null){end();emit(obj("kind","finished"));}
            retire();paused=true;
        }
        super.onStop();
    }
    @Override public void onBackPressed(){
        web.evaluateJavascript("window.mobileBack&&window.mobileBack()",result->{
            if(!"true".equals(result)&&!isFinishing())finish();
        });
    }
    @Override protected void onDestroy(){
        if(owner==this)owner=null;
        main.removeCallbacksAndMessages(null);end();retire();pairs.shutdownNow();
        root.removeView(web);web.removeJavascriptInterface("MoonLink");web.destroy();
        super.onDestroy();
    }
}
