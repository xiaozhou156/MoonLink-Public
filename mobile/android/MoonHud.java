// SPDX-License-Identifier: GPL-3.0-or-later
package com.limelight;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.text.InputType;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.LinearLayout;
import android.widget.TextView;

import com.limelight.preferences.PreferenceConfiguration;
import java.lang.ref.WeakReference;
import org.json.JSONObject;

/** HUD lives above the SurfaceView. Only its visible controls intercept touches. */
final class MoonHud {
    private static final int WRAP=ViewGroup.LayoutParams.WRAP_CONTENT, FULL=ViewGroup.LayoutParams.MATCH_PARENT;
    private static volatile WeakReference<MoonHud> current=new WeakReference<>(null);
    private final Game game;
    private final PreferenceConfiguration config;
    private final FrameLayout root;
    private final String sid;
    private final LinearLayout bar,keyboard;
    private final TextView mode,stats,open,progress,keyboardKey,overlay;
    private final EditText text;
    private String route,detail="",fullStats="",inlineStats="",briefStats="",fps="";
    private long ping;
    private boolean ready;
    private int imeInset;

    static void configure(PreferenceConfiguration p,Intent i){
        JSONObject o;
        try{o=new JSONObject(i.getStringExtra("moon.options"));}catch(Exception e){o=new JSONObject();}
        boolean limited="https".equals(i.getStringExtra("moon.route"));
        int height=o.optInt("resolution",1080);
        if(height!=720&&height!=1080&&height!=1440&&height!=2160)height=1080;
        p.height=limited?720:height;
        p.width=p.height*16/9;
        int fps=o.optInt("fps",60);
        if(fps!=30&&fps!=60&&fps!=90&&fps!=120)fps=60;
        p.fps=limited?30:fps;
        double rate=o.optDouble("bitrate",15);
        p.bitrate=(int)(Math.max(.5,Math.min(limited?2:500,rate))*1000);
        p.enablePerfOverlay=o.optBoolean("stats",false);
        p.touchscreenTrackpad=o.optBoolean("trackpad",true);
        p.playHostAudio=o.optBoolean("hostSound",false);
        p.onscreenController=false;p.usbDriver=false;p.enablePip=false;
        p.enableLatencyToast=false;p.enableHdr=false;p.stretchVideo=false;
        p.videoFormat=PreferenceConfiguration.FormatOption.AUTO;
        switch(o.optString("codec")){
            case "h264":p.videoFormat=PreferenceConfiguration.FormatOption.FORCE_H264;break;
            case "hevc":p.videoFormat=PreferenceConfiguration.FormatOption.FORCE_HEVC;break;
            case "av1":p.videoFormat=PreferenceConfiguration.FormatOption.FORCE_AV1;break;
        }
    }
    static void abort(String sid){
        MoonHud h=current.get();
        if(h!=null&&h.sid.equals(sid))h.game.runOnUiThread(()->{if(!h.game.isFinishing())h.game.finish();});
    }
    static void path(String sid,String route,long rtt){
        MoonHud h=current.get();
        if(h!=null&&h.sid.equals(sid)){
            h.route=route;h.ping=rtt;h.refreshStats();
        }
    }
    private int dp(int v){return Math.round(v*game.getResources().getDisplayMetrics().density);}
    private GradientDrawable pill(int color,int r){
        GradientDrawable d=new GradientDrawable();d.setCornerRadius(dp(r));d.setColor(color);return d;
    }
    private LinearLayout box(){
        LinearLayout b=new LinearLayout(game);b.setOrientation(LinearLayout.HORIZONTAL);
        b.setGravity(Gravity.CENTER);b.setPadding(dp(4),dp(4),dp(4),dp(4));
        b.setBackground(pill(0xf4252629,17));b.setElevation(dp(6));b.setClickable(true);return b;
    }
    private TextView label(String title,int size){
        TextView v=new TextView(game);v.setText(title);v.setTextSize(android.util.TypedValue.COMPLEX_UNIT_DIP,size);
        v.setTextColor(0xfff4f5f7);v.setGravity(Gravity.CENTER);v.setIncludeFontPadding(false);
        return v;
    }
    private TextView button(LinearLayout b,String title,int icon,View.OnClickListener listener){
        TextView v=label(title,13);v.setSingleLine();v.setTypeface(Typeface.DEFAULT,Typeface.BOLD);
        if(icon!=0){v.setCompoundDrawablesWithIntrinsicBounds(icon,0,0,0);v.setCompoundDrawablePadding(dp(5));}
        v.setPadding(dp(title.isEmpty()?10:11),0,dp(title.isEmpty()?10:11),0);v.setMinWidth(dp(41));
        v.setBackgroundResource(android.R.drawable.list_selector_background);v.setOnClickListener(listener);
        b.addView(v,new LinearLayout.LayoutParams(WRAP,dp(41)));return v;
    }
    private void place(View child,int gravity,int x,int y){
        FrameLayout.LayoutParams lp=new FrameLayout.LayoutParams(WRAP,WRAP,gravity);
        lp.leftMargin=lp.rightMargin=dp(x);
        if((gravity&Gravity.VERTICAL_GRAVITY_MASK)==Gravity.BOTTOM)lp.bottomMargin=dp(y);
        else lp.topMargin=dp(y);
        root.addView(child,lp);
    }
    MoonHud(Game activity,PreferenceConfiguration p,TextView originalOverlay){
        game=activity;config=p;sid=game.getIntent().getStringExtra("moon.sid");route=game.getIntent().getStringExtra("moon.route");
        root=new FrameLayout(game){
            @Override protected void onMeasure(int widthSpec,int heightSpec){
                super.onMeasure(widthSpec,heightSpec);
                // Use the same measurement pass as the input row and the active toolbar.
                int width=getMeasuredWidth()-getPaddingLeft()-getPaddingRight();
                int height=getMeasuredHeight()-getPaddingTop()-getPaddingBottom();
                float scale=Math.max(0f,Math.min(1f,(width-dp(8))/(float)dp(395)));
                bar.setScaleX(scale);bar.setScaleY(scale);
                if(overlay.getVisibility()==View.VISIBLE)measureStats(width,height);
            }
        };
        root.setClipToPadding(false);root.setClipChildren(false);
        progress=label("月桥远程   ·   正在打开桌面…",15);progress.setBackgroundColor(Color.BLACK);
        root.addView(progress,new FrameLayout.LayoutParams(FULL,FULL));
        overlay=originalOverlay;
        if(overlay.getParent() instanceof ViewGroup)((ViewGroup)overlay.getParent()).removeView(overlay);
        overlay.setBackground(pill(0xd51c1d20,11));overlay.setPadding(dp(12),dp(8),dp(12),dp(8));
        overlay.setTextColor(Color.WHITE);overlay.setTextSize(android.util.TypedValue.COMPLEX_UNIT_DIP,12);
        overlay.setLineSpacing(dp(2),1);overlay.setVisibility(View.GONE);
        place(overlay,Gravity.LEFT|Gravity.TOP,12,66);
        bar=box();
        TextView hide=button(bar,"",R.drawable.ml_collapse,v->{bar.setVisibility(View.GONE);openBar(false);});
        hide.setContentDescription("收起工具栏");
        keyboardKey=button(bar,"键盘",R.drawable.ml_keyboard,v->toggleKeyboard());
        mode=button(bar,config.touchscreenTrackpad?"触控板":"触摸",R.drawable.ml_mouse,v->switchMouse());
        stats=button(bar,"性能",R.drawable.ml_chart,v->{config.enablePerfOverlay=!config.enablePerfOverlay;refreshStats();});
        TextView exit=button(bar,"断开",R.drawable.ml_exit,v->disconnect());
        exit.setTextColor(0xffffb1b5);exit.setBackground(pill(0xff613638,12));
        place(bar,Gravity.TOP|Gravity.CENTER_HORIZONTAL,0,7);
        open=label("━━",18);open.setMinWidth(dp(84));open.setMinHeight(dp(32));open.setTextColor(0xffd0e3ff);
        open.setBackground(pill(0xdd27282c,16));open.setContentDescription("展开工具栏");
        open.setOnClickListener(v->openBar(true));open.setVisibility(View.GONE);
        place(open,Gravity.TOP|Gravity.CENTER_HORIZONTAL,0,4);
        keyboard=box();keyboard.setVisibility(View.GONE);
        text=new EditText(game);
        text.setHint("输入文字后发送");text.setHintTextColor(0xffb4bac6);text.setTextColor(Color.WHITE);
        text.setTextSize(android.util.TypedValue.COMPLEX_UNIT_DIP,15);text.setSingleLine(true);
        text.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        text.setImeOptions(EditorInfo.IME_ACTION_SEND|EditorInfo.IME_FLAG_NO_EXTRACT_UI|EditorInfo.IME_FLAG_NO_FULLSCREEN|EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        text.setOnEditorActionListener((v,a,e)->{if(e==null||e.getAction()==KeyEvent.ACTION_DOWN)sendText();return true;});
        text.setSaveEnabled(false);text.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        text.setPadding(dp(10),0,dp(10),0);text.setBackground(pill(0xff393a40,10));
        keyboard.addView(text,new LinearLayout.LayoutParams(0,dp(42),1f));
        TextView send=button(keyboard,"发送",0,v->sendText());send.setTextColor(0xffaccaff);
        LinearLayout extra=box();extra.setElevation(0);
        int[] codes={KeyEvent.KEYCODE_ESCAPE,KeyEvent.KEYCODE_TAB,KeyEvent.KEYCODE_META_LEFT,KeyEvent.KEYCODE_DEL,KeyEvent.KEYCODE_ENTER,KeyEvent.KEYCODE_DPAD_LEFT,KeyEvent.KEYCODE_DPAD_RIGHT,KeyEvent.KEYCODE_DPAD_UP,KeyEvent.KEYCODE_DPAD_DOWN};
        String[] names={"Esc","Tab","Win","⌫","回车","←","→","↑","↓"};
        for(int i=0;i<codes.length;i++){final int code=codes[i];button(extra,names[i],0,v->game.moonTap(code));}
        HorizontalScrollView scroller=new HorizontalScrollView(game);scroller.addView(extra);
        scroller.setHorizontalScrollBarEnabled(false);
        keyboard.addView(scroller,new LinearLayout.LayoutParams(0,dp(44),1.85f));
        button(keyboard,"完成",0,v->toggleKeyboard());
        FrameLayout.LayoutParams kl=new FrameLayout.LayoutParams(FULL,WRAP,Gravity.BOTTOM);
        kl.bottomMargin=dp(4);kl.leftMargin=kl.rightMargin=dp(7);
        root.addView(keyboard,kl);
        keyboardKey.setEnabled(false);mode.setEnabled(false);
        root.setOnApplyWindowInsetsListener((v,insets)->{
            int left=0,top=0,right=0,bottom=0;
            imeInset=0;
            if(Build.VERSION.SDK_INT>=30){
                imeInset=insets.getInsets(WindowInsets.Type.ime()).bottom;
                android.graphics.Insets safe=insets.getInsets(WindowInsets.Type.displayCutout()|WindowInsets.Type.navigationBars());
                left=safe.left;right=safe.right;top=safe.top;bottom=safe.bottom;
            }else if(Build.VERSION.SDK_INT>=28&&insets.getDisplayCutout()!=null){
                android.view.DisplayCutout cut=insets.getDisplayCutout();
                left=cut.getSafeInsetLeft();right=cut.getSafeInsetRight();top=cut.getSafeInsetTop();bottom=cut.getSafeInsetBottom();
            }
            if(Build.VERSION.SDK_INT<30&&insets.getSystemWindowInsetBottom()>dp(90)){
                imeInset=insets.getSystemWindowInsetBottom();
                left=Math.max(left,insets.getSystemWindowInsetLeft());right=Math.max(right,insets.getSystemWindowInsetRight());
            }
            v.setPadding(left,top,right,Math.max(bottom,imeInset));
            return insets;
        });
        game.addContentView(root,new ViewGroup.LayoutParams(FULL,FULL));
        current=new WeakReference<>(this);root.requestApplyInsets();
        if(!MoonHome.active(sid))game.finish();
    }

    private void openBar(boolean shown){
        bar.setVisibility(shown?View.VISIBLE:View.GONE);
        open.setVisibility(shown?View.GONE:View.VISIBLE);
    }
    private void switchMouse(){
        if(!ready)return;
        config.touchscreenTrackpad=!config.touchscreenTrackpad;game.moonMouse();
        mode.setText(config.touchscreenTrackpad?"触控板":"触摸");
    }
    private void sendText(){
        if(!ready)return;
        String message=text.getText().toString();
        if(message.isEmpty())game.moonTap(KeyEvent.KEYCODE_ENTER);
        else{game.moonText(message);text.setText("");}
    }
    void toggleKeyboard(){
        if(!ready)return;
        InputMethodManager ime=(InputMethodManager)game.getSystemService(Context.INPUT_METHOD_SERVICE);
        if(keyboard.getVisibility()==View.VISIBLE){
            ime.hideSoftInputFromWindow(text.getWindowToken(),0);
            keyboard.setVisibility(View.GONE);text.clearFocus();game.moonFocus();
        }else{
            keyboard.setVisibility(View.VISIBLE);
            text.requestFocus();text.post(()->ime.showSoftInput(text,InputMethodManager.SHOW_IMPLICIT));
        }
    }
    void connected(){
        if(!MoonHome.active(sid)){game.finish();return;}
        ready=true;progress.setVisibility(View.GONE);
        keyboardKey.setEnabled(true);mode.setEnabled(true);refreshStats();
        MoonHome.playing(sid);
    }
    void update(String s){detail=s;refreshStats();}
    void loading(String stage){if(!ready)progress.setText("月桥远程   ·   "+stage);}
    private void refreshStats(){
        boolean show=config.enablePerfOverlay;
        stats.setBackground(pill(show?0xff344561:0x00000000,11));
        stats.setTextColor(show?0xffbfd8ff:0xfff4f5f7);
        overlay.setVisibility(show&&ready?View.VISIBLE:View.GONE);
        if(show){
            String routeName="https".equals(route)?"加密中转":"turn".equals(route)?"高速中转":"direct".equals(route)?"局域网直连":"P2P 直连";
            String path=routeName+(ping>0?"  ·  "+ping+" ms":"");
            fullStats=path+"\n"+(detail.isEmpty()?"正在统计…":detail);
            inlineStats=fullStats.replace("\n","   |   ");
            int end=detail.indexOf(" FPS");
            fps=end>0?detail.substring(detail.lastIndexOf(' ',end-1)+1,end+4):"";
            briefStats=(ping>0?ping+" ms":routeName)+(fps.isEmpty()?"":"   ·   "+fps);
            root.requestLayout();
        }
    }
    private void measureStats(int width,int height){
        FrameLayout.LayoutParams lp=(FrameLayout.LayoutParams)overlay.getLayoutParams();
        View controls=bar.getVisibility()==View.VISIBLE?bar:open;
        int toolbarTop=((FrameLayout.LayoutParams)controls.getLayoutParams()).topMargin;
        int top=toolbarTop+controls.getMeasuredHeight()+dp(9);
        int limit=height-dp(8);
        boolean typing=keyboard.getVisibility()==View.VISIBLE;
        if(typing)limit-=keyboard.getMeasuredHeight()+((FrameLayout.LayoutParams)keyboard.getLayoutParams()).bottomMargin;
        int maxWidth=width-lp.leftMargin-lp.rightMargin;
        boolean compact=typing||imeInset>0,beside=false,stacked=false;
        int pad=dp(8);
        String value=fullStats;
        if(compact){
            // A tall IME can leave no row between the controls. Use the free
            // side of the toolbar in that case, without moving its buttons.
            android.graphics.Paint.FontMetricsInt font=overlay.getPaint().getFontMetricsInt();
            // Fallback fonts can be a little taller than the primary typeface.
            int line=font.bottom-font.top+dp(2);
            pad=Math.min(dp(5),(limit-top-line)/2);
            if(pad<dp(3)){
                beside=true;
                pad=dp(5);
                maxWidth=(width-controls.getMeasuredWidth())/2-lp.leftMargin-dp(8);
            }
            int room=maxWidth-2*dp(12)-1;
            value=inlineStats;
            if(overlay.getPaint().measureText(value)>room)value=briefStats;
            if(overlay.getPaint().measureText(value)>room){
                value=ping>0?ping+" ms":fps;
                if(overlay.getPaint().measureText(value)>room)value="";
                if(beside&&ping>0&&!value.isEmpty()&&!fps.isEmpty()&&
                        overlay.getPaint().measureText(fps)<=room&&limit>=toolbarTop+controls.getMeasuredHeight()){
                    value+="\n"+fps;
                    stacked=true;
                }
            }
        }
        lp.gravity=Gravity.TOP|(compact&&!beside?Gravity.CENTER_HORIZONTAL:Gravity.LEFT);
        overlay.setGravity(stacked?Gravity.CENTER_HORIZONTAL:Gravity.LEFT);
        overlay.setPadding(dp(12),pad,dp(12),pad);
        if(!TextUtils.equals(overlay.getText(),value))overlay.setText(value);
        overlay.measure(View.MeasureSpec.makeMeasureSpec(Math.max(0,maxWidth),View.MeasureSpec.AT_MOST),
                        View.MeasureSpec.makeMeasureSpec(0,View.MeasureSpec.UNSPECIFIED));
        if(beside)top=Math.max(dp(3),toolbarTop+(controls.getMeasuredHeight()-overlay.getMeasuredHeight())/2);
        lp.topMargin=top;
        // Never expose half a line, even during a floating-window resize.
        if(value.isEmpty()||top+overlay.getMeasuredHeight()>limit||(compact&&overlay.getLineCount()>(stacked?2:1))){
            int zero=View.MeasureSpec.makeMeasureSpec(0,View.MeasureSpec.EXACTLY);
            overlay.measure(zero,zero);
        }
    }
    void back(){
        if(keyboard.getVisibility()==View.VISIBLE)toggleKeyboard();
        else if(open.getVisibility()==View.VISIBLE)openBar(true);
        else disconnect();
    }
    private void disconnect(){
        game.setResult(Activity.RESULT_OK);game.finish();
    }
    void close(){
        ready=false;text.setText("");
        if(current.get()==this)current.clear();
    }
}
