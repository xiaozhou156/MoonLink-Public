// SPDX-License-Identifier: GPL-3.0-only
// Inside Session::exec, on SDL's input thread. No extra topmost window over
// the stream. Desktop users keep a small local escape route above the video.
    struct {
        int selected=-1,pressed=-2,w=0,h=0,pixels=0,pixelHeight=0,link=0;
        int savedCursor=-1;
        bool open=false,hint=true,restore=false,confirm=false,compact=false,peek=false;
        bool absolute=false,stats=false,touch=false;
        bool swallowed[SDL_NUM_SCANCODES]={};
        Uint32 last=0,edge=0,sampled=0;
    } bar;
    const auto updateHudSize=[&]{
        SDL_GetWindowSize(m_Window,&bar.w,&bar.h);
        bar.pixelHeight=bar.h;bar.pixels=bar.w;
#if SDL_VERSION_ATLEAST(2,26,0)
        SDL_GetWindowSizeInPixels(m_Window,&bar.pixels,&bar.pixelHeight);
#endif
        if(bar.pixels>0&&bar.pixelHeight>0)MoonHud::sizeFor(bar.pixels,bar.pixelHeight);
    };
    const auto pixelX=[&](int x){return qRound(x*double(bar.pixels)/qMax(1,bar.w));};
    const auto pixelY=[&](int y){return qRound(y*double(bar.pixelHeight)/qMax(1,bar.h));};
    const auto hitHud=[&](int x,int y){
        return bar.compact?MoonHud::dockTarget(pixelX(x),pixelY(y),bar.pixels)
                          :MoonHud::target(pixelX(x),pixelY(y),bar.pixels);
    };
    const auto drawHud=[&](){
        bar.link=MoonHud::transport.load();
        bar.absolute=m_InputHandler->m_AbsoluteMouseMode;
        bar.stats=m_OverlayManager.isOverlayEnabled(Overlay::OverlayDebug);
        if(!bar.compact&&!bar.hint&&!bar.open){
            m_OverlayManager.setOverlayState(Overlay::OverlayToolbar,false);
            return;
        }
        auto key=QString("%1,%2,%3,%4,%5,%6,%7,%8").arg(bar.selected).arg(int((SDL_GetWindowFlags(m_Window)&SDL_WINDOW_FULLSCREEN)!=0))
            .arg(int(bar.absolute)).arg(int(bar.stats)).arg(int(bar.confirm))
            .arg(int(m_Preferences->quitAppAfter)).arg(int(bar.hint)).arg(int(bar.compact));
        m_OverlayManager.updateOverlayText(Overlay::OverlayToolbar,key.toUtf8().constData());
        m_OverlayManager.setOverlayState(Overlay::OverlayToolbar,true);
    };
    const auto dockCursor=[&](bool inside){
        if(inside&&bar.savedCursor<0){
            bar.savedCursor=SDL_ShowCursor(SDL_QUERY);
            if(bar.savedCursor==SDL_DISABLE)SDL_ShowCursor(SDL_ENABLE);
        }else if(!inside&&bar.savedCursor>=0){
            if(m_InputHandler->isCaptureActive()&&bar.savedCursor==SDL_DISABLE)SDL_ShowCursor(SDL_DISABLE);
            bar.savedCursor=-1;
        }
    };
    const auto closeHud=[&](bool restore){
        dockCursor(false);
        if(bar.open&&bar.restore&&restore)m_InputHandler->setCaptureActive(true);
        bar.hint=false;bar.open=false;bar.peek=false;bar.confirm=false;bar.touch=false;
        bar.compact=m_InputHandler->m_AbsoluteMouseMode;
        bar.edge=0;bar.pressed=-2;bar.selected=-1;drawHud();
    };
    const auto openHud=[&](int index,bool peek=false){
        if(!bar.open) {
            dockCursor(false);
            bar.restore=m_InputHandler->isCaptureActive();
            m_InputHandler->raiseAllKeys();
            m_InputHandler->setCaptureActive(false);
            SDL_ShowCursor(SDL_ENABLE);
        }
        bar.edge=0;bar.last=SDL_GetTicks();bar.hint=false;bar.compact=false;bar.confirm=false;
        bar.open=true;bar.peek=peek;bar.selected=index;drawHud();
    };
    const auto activateHud=[&](int choice){
        if(bar.compact){
            if(choice==MoonHud::showTools){
                if(bar.confirm){bar.confirm=false;drawHud();}
                else openHud(-1);
                return;
            }
            if(choice==2){
                bar.confirm=false;
                m_InputHandler->performSpecialKeyCombo(SdlInputHandler::KeyComboToggleStatsOverlay);
                drawHud();return;
            }
            if(choice!=4)return;
            // Auto-quit can close a remote app. Always show the full warning.
            if(m_Preferences->quitAppAfter&&!bar.confirm)openHud(4);
        }
        if(choice==4&&!bar.confirm){
            bar.confirm=true;bar.selected=4;bar.last=SDL_GetTicks();bar.peek=false;drawHud();return;
        }
        closeHud(true);
        switch(choice){
            case 0:m_InputHandler->performSpecialKeyCombo(SdlInputHandler::KeyComboToggleFullScreen);break;
            case 1:m_InputHandler->performSpecialKeyCombo(SdlInputHandler::KeyComboToggleMouseMode);break;
            case 2:m_InputHandler->performSpecialKeyCombo(SdlInputHandler::KeyComboToggleStatsOverlay);break;
            case 3:m_InputHandler->performSpecialKeyCombo(SdlInputHandler::KeyComboToggleMinimize);break;
            case 4:m_InputHandler->performSpecialKeyCombo(SdlInputHandler::KeyComboQuit);break;
        }
    };
    // SDL's motion batching may have already consumed the last move at the edge.
    // Recheck the real window-relative pointer as well as each input event.
    const auto hoverDock=[&](int x,int y,Uint32 held,Uint32 now){
        const int i=held?-1:hitHud(x,y);
        dockCursor(i>=0);
        if(bar.selected!=i){bar.selected=i;drawHud();}
        if(i>=0&&!bar.confirm&&pixelY(y)<=qRound(6*MoonHud::scale())){
            if(!bar.edge)bar.edge=now?now:1;
            else if(now-bar.edge>=180)openHud(-1,true);
        }else bar.edge=0;
        return i>=0;
    };
    updateHudSize();
    bar.last=SDL_GetTicks();
    drawHud();
    const auto tickToolbar=[&]{
        Uint32 t=SDL_GetTicks();
        if(bar.absolute!=m_InputHandler->m_AbsoluteMouseMode&&!bar.open)closeHud(false);
        if(bar.link!=MoonHud::transport.load()||bar.stats!=m_OverlayManager.isOverlayEnabled(Overlay::OverlayDebug)){
            if(bar.open||bar.hint||bar.stats!=m_OverlayManager.isOverlayEnabled(Overlay::OverlayDebug))drawHud();
            else bar.link=MoonHud::transport.load();
        }
        if(bar.pressed!=-2)return;
        if((bar.hint&&t-bar.last>=4200)||(bar.open&&t-bar.last>=15000))closeHud(true);
        if(bar.compact&&bar.confirm&&t-bar.last>=5000){bar.confirm=false;drawHud();}
        if(!bar.compact||t-bar.sampled<16)return;
        bar.sampled=t;
        if(SDL_GetMouseFocus()!=m_Window||SDL_GetKeyboardFocus()!=m_Window){
            bar.edge=0;dockCursor(false);return;
        }
        int mx,my;
        auto held=SDL_GetMouseState(&mx,&my);
        hoverDock(mx,my,held,t);
    };
    const auto handleToolbar=[&](SDL_Event& e)->bool{
        if(e.type==SDL_WINDOWEVENT){
            if(e.window.event==SDL_WINDOWEVENT_SIZE_CHANGED||e.window.event==SDL_WINDOWEVENT_RESTORED||
               e.window.event==SDL_WINDOWEVENT_SHOWN){
                updateHudSize();drawHud();
            }
            if(e.window.event==SDL_WINDOWEVENT_LEAVE){
                bar.edge=0;dockCursor(false);
                if(bar.peek&&bar.pressed==-2)closeHud(true);
            }
            if(e.window.event==SDL_WINDOWEVENT_FOCUS_LOST){
                closeHud(true);
                SDL_memset(bar.swallowed,0,sizeof(bar.swallowed));
            }
            return false;
        }
        if(e.type==SDL_KEYDOWN||e.type==SDL_KEYUP){
            auto scan=e.key.keysym.scancode;
            int mods=e.key.keysym.mod;
            bool ctrlAlt=(mods&KMOD_CTRL)&&(mods&KMOD_ALT);
            bool shortcut=ctrlAlt&&(mods&KMOD_SHIFT);
            if(unsigned(scan)<SDL_NUM_SCANCODES&&bar.swallowed[scan]){
                if(e.type==SDL_KEYUP)bar.swallowed[scan]=false;
                return true;
            }
            bool menuKey=(scan==SDL_SCANCODE_SPACE&&shortcut)||(scan==SDL_SCANCODE_F12&&ctrlAlt);
            if(e.type==SDL_KEYDOWN&&menuKey&&!e.key.repeat&&SDL_GetMouseState(nullptr,nullptr)==0){
                bar.swallowed[scan]=true;
                if(bar.open)closeHud(true);else openHud(0);
                return true;
            }
            if(!bar.open){
                if(bar.compact&&bar.confirm&&e.type==SDL_KEYDOWN){
                    bar.confirm=false;drawHud();
                    if(scan==SDL_SCANCODE_ESCAPE){bar.swallowed[scan]=true;return true;}
                }
                return false;
            }
            if(e.type==SDL_KEYDOWN){
                if(unsigned(scan)<SDL_NUM_SCANCODES)bar.swallowed[scan]=true;
                bar.last=SDL_GetTicks();
                if(scan==SDL_SCANCODE_ESCAPE){closeHud(true);return true;}
                if(scan==SDL_SCANCODE_LEFT||scan==SDL_SCANCODE_RIGHT||scan==SDL_SCANCODE_TAB){
                    bool prev=scan==SDL_SCANCODE_LEFT||(scan==SDL_SCANCODE_TAB&&(mods&KMOD_SHIFT));
                    bar.selected=bar.selected<0?(prev?MoonHud::steps-1:0):(bar.selected+(prev?MoonHud::steps-1:1))%MoonHud::steps;
                    bar.confirm=false;bar.peek=false;drawHud();
                }
                else if(!e.key.repeat&&(scan==SDL_SCANCODE_RETURN||scan==SDL_SCANCODE_KP_ENTER||scan==SDL_SCANCODE_SPACE))activateHud(bar.selected);
                else if(shortcut&&!e.key.repeat){
                    for(const auto& special:m_InputHandler->m_SpecialKeyCombos){
                        if(special.enabled&&(special.scanCode==scan||special.keyCode==e.key.keysym.sym)){
                            closeHud(true);
                            m_InputHandler->performSpecialKeyCombo(special.keyCombo);
                            break;
                        }
                    }
                }
            }
            return true;
        }
        if(e.type==SDL_MOUSEMOTION){
            if(e.motion.which==SDL_TOUCH_MOUSEID)return true;
            int x=e.motion.x,y=e.motion.y;
            if(bar.compact){
                if(bar.pressed!=-2)return true;
                return hoverDock(x,y,e.motion.state,SDL_GetTicks());
            }
            if(!bar.open){
                if(!bar.hint||e.motion.state||!m_InputHandler->m_AbsoluteMouseMode||hitHud(x,y)<0)return false;
                openHud(hitHud(x,y),true);
            }
            if(bar.peek&&bar.pressed==-2&&(pixelY(y)>qRound(113*MoonHud::scale())||
                 qAbs(pixelX(x)-bar.pixels/2)>qRound(MoonHud::width*MoonHud::scale()/2))){
                closeHud(true);return false;
            }
            bar.last=SDL_GetTicks();int i=hitHud(x,y);
            if(bar.selected!=i){bar.selected=i;drawHud();}
            return true;
        }
        if(e.type==SDL_MOUSEBUTTONDOWN||e.type==SDL_MOUSEBUTTONUP){
            if(e.button.which==SDL_TOUCH_MOUSEID)return true;
            int i=hitHud(e.button.x,e.button.y);
            if(bar.compact){
                if(e.type==SDL_MOUSEBUTTONDOWN){
                    if(i<0){
                        if(bar.confirm){bar.confirm=false;drawHud();}
                        return false;
                    }
                    dockCursor(true);bar.edge=0;bar.touch=false;
                    bar.pressed=e.button.button==SDL_BUTTON_LEFT?i:-1;
                }else{
                    if(bar.pressed==-2||bar.touch)return false;
                    int pressed=bar.pressed;bar.pressed=-2;
                    if(i==pressed&&pressed>=0&&e.button.button==SDL_BUTTON_LEFT)activateHud(pressed);
                }
                return true;
            }
            if(e.type==SDL_MOUSEBUTTONDOWN&&!bar.open&&bar.hint&&m_InputHandler->m_AbsoluteMouseMode&&i>=0)openHud(i);
            if(!bar.open)return false;
            bar.last=SDL_GetTicks();
            if(e.type==SDL_MOUSEBUTTONDOWN){
                bar.pressed=e.button.button==SDL_BUTTON_LEFT?i:-1;
            }else if(bar.pressed!=-2){
                int pressed=bar.pressed;bar.pressed=-2;
                if(pressed==i||pressed<0)activateHud(pressed);
            }
            return true;
        }
        if(e.type==SDL_MOUSEWHEEL)return bar.open;
        if(e.type==SDL_FINGERDOWN||e.type==SDL_FINGERUP||e.type==SDL_FINGERMOTION){
            int i=hitHud(int(e.tfinger.x*bar.w),int(e.tfinger.y*bar.h));
            if(bar.compact){
                if(e.type==SDL_FINGERDOWN&&i>=0){bar.touch=true;bar.pressed=i;bar.edge=0;return true;}
                if(!bar.touch)return false;
                if(e.type==SDL_FINGERUP){
                    int pressed=bar.pressed;bar.pressed=-2;bar.touch=false;
                    if(pressed==i&&i>=0)activateHud(i);
                }
                return true;
            }
            if(!bar.open&&e.type==SDL_FINGERDOWN&&((bar.hint&&i>=0)||(e.tfinger.y<.013f&&qAbs(e.tfinger.x-.5f)<.15f)))openHud(i);
            if(!bar.open)return false;
            bar.last=SDL_GetTicks();
            if(e.type==SDL_FINGERDOWN)bar.pressed=i;
            if(e.type==SDL_FINGERUP){
                int pressed=bar.pressed;bar.pressed=-2;
                if(pressed==i&&i>=0)activateHud(i);
            }
            return true;
        }
        return false;
    };
