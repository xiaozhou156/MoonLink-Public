// Reuse the exact native overlay painter, event handler, and SDL upload path.
// Only the remote controller action target is replaced with a local counter.
#define SDL_MAIN_HANDLED
#include "streaming/video/moonhud.h"
#include "streaming/video/overlaymanager.h"
#include <QGuiApplication>
#include <QImage>
#include <cstdio>
#include <thread>
#include <stdexcept>
static int assertions;
static void check(bool v,const char* message){
    if(!v)throw std::runtime_error(message);
    ++assertions;
}
struct SdlInputHandler {
    bool m_AbsoluteMouseMode=true,captured=true;int raised=0;
    enum KeyCombo {KeyComboToggleFullScreen,KeyComboToggleMouseMode,KeyComboToggleStatsOverlay,KeyComboToggleMinimize,KeyComboQuit};
    int actions[5]={};
    struct Shortcut { KeyCombo keyCombo; SDL_Keycode keyCode; SDL_Scancode scanCode; bool enabled; };
    Shortcut m_SpecialKeyCombos[3]={{KeyComboQuit,SDLK_q,SDL_SCANCODE_Q,true},{KeyComboToggleStatsOverlay,SDLK_s,SDL_SCANCODE_S,true},{KeyComboToggleMinimize,SDLK_d,SDL_SCANCODE_D,true}};
    Overlay::OverlayManager* overlays;
    bool isCaptureActive() const {return captured;}
    void setCaptureActive(bool v){captured=v;}
    void raiseAllKeys(){raised++;}
    void performSpecialKeyCombo(KeyCombo c){
        ++actions[int(c)];
        if(c==KeyComboToggleStatsOverlay)overlays->setOverlayState(Overlay::OverlayDebug,!overlays->isOverlayEnabled(Overlay::OverlayDebug));
        if(c==KeyComboToggleMouseMode)m_AbsoluteMouseMode=!m_AbsoluteMouseMode;
    }
};
struct Consumer:Overlay::IOverlayRenderer {
    Overlay::OverlayManager* overlays;
    int count[3]={};int w[3]={},h[3]={};
    bool ok=true;
    void notifyOverlayUpdated(Overlay::OverlayType i) override{
        auto bmp=overlays->getUpdatedOverlaySurface(i);
        if(bmp){
            ++count[i];w[i]=bmp->w;h[i]=bmp->h;
            ok=ok&&bmp->format->format==SDL_PIXELFORMAT_ARGB8888&&bmp->pitch>=4*bmp->w;
            SDL_FreeSurface(bmp);
        }
    }
};
static void verifySize(int sw,int sh){
    struct Prefs {bool quitAppAfter=false;} prefs;
    auto m_Preferences=&prefs;
    auto m_Window=SDL_CreateWindow("MoonLink test",SDL_WINDOWPOS_UNDEFINED,SDL_WINDOWPOS_UNDEFINED,sw,sh,SDL_WINDOW_HIDDEN);
    check(m_Window!=nullptr,"create SDL window");
    Overlay::OverlayManager m_OverlayManager;
    Consumer renderer;renderer.overlays=&m_OverlayManager;
    SdlInputHandler input;input.overlays=&m_OverlayManager;
    auto m_InputHandler=&input;
    #include "streaming/moontoolbar.inl"
    m_OverlayManager.setOverlayRenderer(&renderer);
    check(renderer.count[2]>=1&&renderer.w[2]<=bar.pixels,"initial toolbar after renderer attach");
    check(bar.hint&&!bar.open&&input.captured,"intro does not steal capture");
    check(MoonHud::updateTransport("link direct 5"),"direct route");
    tickToolbar();
    check(bar.link==10005&&MoonHud::transportLabel(bar.link).contains("P2P"),"direct RTT in toolbar");
    check(MoonHud::updateTransport("link https 42"),"switch to private gateway");
    tickToolbar();
    check(bar.link==20042&&MoonHud::transportLabel(bar.link).contains("42 ms")&&MoonHud::transportLabel(bar.link).contains("HTTPS"),"relay RTT in toolbar");
    check(!MoonHud::updateTransport("link unknown 65535")&&bar.link==MoonHud::transport.load(),"reject invalid route");
    MoonHud::transport.store(0);
    bar.last=SDL_GetTicks()-4500;tickToolbar();
    check(!bar.hint&&bar.compact&&m_OverlayManager.isOverlayEnabled(Overlay::OverlayToolbar),"desktop strip persists after intro");
    check(renderer.w[2]==qRound(MoonHud::dockWidth*MoonHud::scale()),"compact native surface uploaded");
    auto key=[&](SDL_Scancode scan,bool chord=false){
        SDL_Event ev={};ev.type=SDL_KEYDOWN;ev.key.keysym.scancode=scan;
        if(chord)ev.key.keysym.mod=KMOD_CTRL|KMOD_SHIFT|KMOD_ALT;
        check(handleToolbar(ev),"keydown consumed");ev.type=SDL_KEYUP;check(handleToolbar(ev),"keyup consumed");
    };
    auto menu=[&]{key(SDL_SCANCODE_SPACE,true);check(bar.open&&!input.captured&&input.raised>0,"local menu");};
    auto click=[&](int i){
        auto s=MoonHud::scale();
        auto x=(bar.w-MoonHud::width*s)/2+(MoonHud::itemStart+(i+.5)*MoonHud::itemWidth)*s;
        SDL_Event ev={};ev.type=SDL_MOUSEMOTION;ev.motion.x=int(x);ev.motion.y=int(49*s);
        check(handleToolbar(ev),"motion captured");
        check(bar.selected==i,"hover hit target");
        ev.type=SDL_MOUSEBUTTONDOWN;ev.button.button=SDL_BUTTON_LEFT;ev.button.x=int(x);ev.button.y=int(49*s);
        check(handleToolbar(ev),"local down");
        ev.type=SDL_MOUSEBUTTONUP;check(handleToolbar(ev),"local up");
    };
    auto dockClick=[&](int dx,int y=17){
        auto s=MoonHud::scale();
        int x=(bar.w-qRound(MoonHud::dockWidth*s))/2+qRound(dx*s);
        SDL_Event e={};e.type=SDL_MOUSEBUTTONDOWN;e.button.button=SDL_BUTTON_LEFT;e.button.x=x;e.button.y=qRound(y*s);
        check(handleToolbar(e),"dock mouse down consumed");e.type=SDL_MOUSEBUTTONUP;
        check(handleToolbar(e),"dock mouse up consumed");
    };
    dockClick(48);check(bar.open&&!input.captured&&!bar.compact,"open from visible desktop strip");
    key(SDL_SCANCODE_ESCAPE);
    dockClick(135);check(bar.compact&&input.captured&&m_OverlayManager.isOverlayEnabled(Overlay::OverlayDebug),"one click stats");
    dockClick(135);check(!m_OverlayManager.isOverlayEnabled(Overlay::OverlayDebug),"one click hide stats");
    dockClick(228);check(bar.compact&&bar.confirm&&input.actions[4]==0,"inline confirmation");
    dockClick(48);check(!bar.confirm&&input.actions[4]==0,"cancel inline");
    dockClick(228);bar.last=SDL_GetTicks()-5100;tickToolbar();check(!bar.confirm,"confirmation times out");
    dockClick(228);dockClick(228);check(input.actions[4]==1,"same-position exit");
    input.actions[4]=input.actions[2]=0;
    prefs.quitAppAfter=true;
    dockClick(228);check(bar.open&&bar.confirm&&!bar.compact,"destructive mode shows full warning");
    key(SDL_SCANCODE_ESCAPE);prefs.quitAppAfter=false;
    SDL_Event letterbox={};letterbox.type=SDL_MOUSEBUTTONUP;letterbox.button.x=sw/2;letterbox.button.y=0;
    check(!handleToolbar(letterbox),"drag release over strip reaches host");
    check(!hoverDock(sw/2,0,SDL_BUTTON_LMASK,100),"held mouse does not summon bar");
    hoverDock(sw/2,0,0,100);hoverDock(sw/2,0,0,305);
    check(bar.open&&bar.peek,"edge dwell works even without another move");
    SDL_Event leave={};leave.type=SDL_MOUSEMOTION;leave.motion.x=sw/2;leave.motion.y=sh/2;
    check(!handleToolbar(leave)&&bar.compact&&input.captured,"desktop pointer returns to host");
    SDL_Event f12={};f12.type=SDL_KEYDOWN;f12.key.keysym.scancode=SDL_SCANCODE_F12;f12.key.keysym.mod=KMOD_CTRL|KMOD_ALT;
    check(handleToolbar(f12)&&bar.open,"Ctrl Alt F12");
    f12.type=SDL_KEYUP;check(handleToolbar(f12),"F12 release consumed");key(SDL_SCANCODE_ESCAPE);
    SDL_Event touch={};touch.type=SDL_FINGERDOWN;touch.tfinger.x=.5f;touch.tfinger.y=12*MoonHud::scale()/bar.h;
    check(handleToolbar(touch),"local touch down");touch.type=SDL_FINGERUP;
    check(handleToolbar(touch)&&input.actions[2]==1,"touch toggles compact stats");
    dockClick(135);input.actions[2]=0;
    menu();key(SDL_SCANCODE_RIGHT);check(bar.selected==1,"next action");
    key(SDL_SCANCODE_ESCAPE);check(!bar.open&&input.captured,"capture returned");
    for(int i=0;i<4;i++){
        menu();click(i);tickToolbar();check(input.actions[i]==1&&!bar.open&&input.captured,"clicked action");
        if(i==1){
            check(!bar.compact&&!m_OverlayManager.isOverlayEnabled(Overlay::OverlayToolbar),"no permanent strip over relative game input");
            input.m_AbsoluteMouseMode=true;tickToolbar();
            check(bar.compact,"desktop strip returns after game mode");
        }
    }
    menu();click(4);check(bar.confirm&&bar.open&&input.actions[4]==0,"first disconnect awaits confirmation");
    click(5);check(!bar.open&&input.actions[4]==0,"cancel disconnect");
    menu();click(4);click(4);check(!bar.open&&input.actions[4]==1,"confirmed disconnect");
    menu();key(SDL_SCANCODE_LEFT);key(SDL_SCANCODE_RETURN);check(!bar.open,"collapse via keyboard");
    menu();key(SDL_SCANCODE_D,true);check(input.actions[3]==2&&!bar.open,"shortcut while menu open");
    menu();key(SDL_SCANCODE_Q,true);check(input.actions[4]==2&&!bar.open,"disconnect shortcut works over open menu");
    menu();bar.last=SDL_GetTicks()-16000;tickToolbar();check(!bar.open,"no stuck menu");
    SDL_Event normal={};normal.type=SDL_MOUSEMOTION;normal.motion.x=sw/2;normal.motion.y=sh/2;
    check(!handleToolbar(normal),"ordinary input goes to stream");
    m_OverlayManager.updateOverlayText(Overlay::OverlayStatusUpdate,"Poor connection to PC");
    m_OverlayManager.setOverlayState(Overlay::OverlayStatusUpdate,true);
    check(renderer.count[1]>0,"quality warning delivered");
    m_OverlayManager.updateOverlayText(Overlay::OverlayDebug,MoonHud::sample());
    int head=renderer.h[0];
    menu();check(renderer.h[0]>head,"stats avoid open toolbar");
    m_OverlayManager.setOverlayRenderer(nullptr);
    int count=renderer.count[2];m_OverlayManager.setOverlayRenderer(&renderer);
    check(renderer.count[2]>count&&renderer.ok,"redraw on decoder reset");
    if(sw==1280){
        std::thread updates([&](){for(int n=0;n<32;n++)m_OverlayManager.updateOverlayText(Overlay::OverlayDebug,MoonHud::sample());});
        for(int n=0;n<12;n++){closeHud(true);openHud(n%6);}
        updates.join();check(renderer.ok,"concurrent stats and menu");
    }
    closeHud(true);
    m_OverlayManager.setOverlayRenderer(nullptr);
    SDL_DestroyWindow(m_Window);
}
int main(int argc,char** argv){
    QGuiApplication app(argc,argv);
    SDL_SetMainReady();
    try {
        check(SDL_Init(SDL_INIT_VIDEO)==0,"video startup");
        verifySize(640,360);verifySize(1280,720);verifySize(1920,1080);verifySize(3840,2160);
        SDL_Quit();
        printf("PASS native HUD, %d assertions across 360p / 720p / 1080p / 4K\n",assertions);
        return 0;
    }catch(const std::exception& e){fprintf(stderr,"FAIL %s: %s\n",e.what(),SDL_GetError());return 2;}
}
