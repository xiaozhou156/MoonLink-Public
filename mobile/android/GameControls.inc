    private MoonHud moonHud;
    void moonMouse() {
        for (int i = 0; i < touchContextMap.length; ++i) {
            if (touchContextMap[i] != null) touchContextMap[i].cancelTouch();
            touchContextMap[i] = prefConfig.touchscreenTrackpad
                ? new RelativeTouchContext(conn,i,REFERENCE_HORIZ_RES,REFERENCE_VERT_RES,streamView,prefConfig)
                : new AbsoluteTouchContext(conn,i,streamView);
        }
    }
    void moonTap(int code) {
        if (!connected) return;
        keyboardEvent(true, (short)code);
        keyboardEvent(false, (short)code);
    }
    void moonText(String text) {
        if (!connected) return;
        for(int start=0;start<text.length();){
            int end=Math.min(start+128,text.length());
            if(end<text.length()&&Character.isHighSurrogate(text.charAt(end-1)))end--;
            conn.sendUtf8Text(text.substring(start,end));
            start=end;
        }
    }
    void moonFocus() { streamView.requestFocus(); }
    @Override public void onBackPressed() {
        if (moonHud != null) moonHud.back();
        else {setResult(RESULT_OK);finish();}
    }
    @Override public boolean dispatchKeyEvent(KeyEvent event) {
        if (event.getKeyCode() == KeyEvent.KEYCODE_BACK && !event.isFromSource(InputDevice.SOURCE_MOUSE)
                && !event.isFromSource(InputDevice.SOURCE_MOUSE_RELATIVE)) {
            if (event.getAction() == KeyEvent.ACTION_UP && !event.isCanceled()) onBackPressed();
            return true;
        }
        return super.dispatchKeyEvent(event);
    }
