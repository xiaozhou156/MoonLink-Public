// Test-only playback of generated local YUV frames. No transport or remote input.
#pragma once
#include "streaming/video/ffmpeg-renderers/sdlvid.h"
#include "streaming/video/moonhud.h"

class StreamingFrameCheck {
public:
    static int run(){
        const int width=1440,height=900;
        if(SDL_InitSubSystem(SDL_INIT_VIDEO)!=0)return 21;
        auto window=SDL_CreateWindow("MoonLink test",SDL_WINDOWPOS_UNDEFINED,SDL_WINDOWPOS_UNDEFINED,width,height,SDL_WINDOW_HIDDEN);
        if(!window)return 22;
        NvComputer host;NvApp app;app.id=1;app.name="Fixture";
        Session session(&host,app);
        session.m_Window=window;
        Session::s_ActiveSession=&session;
        auto& manager=session.getOverlayManager();
        MoonHud::updateTransport("link direct 12");
        int result=0;
        {
            SdlRenderer renderer;
            DECODER_PARAMETERS params={};
            params.window=window;
            params.videoFormat=VIDEO_FORMAT_H264;
            params.width=width;params.height=height;params.frameRate=60;
            if(!renderer.initialize(&params))return 23;
            renderer.prepareToRender();
            manager.setOverlayRenderer(&renderer);
            SDL_RendererInfo info={};SDL_GetRendererInfo(renderer.m_Renderer,&info);
            auto target=SDL_CreateTexture(renderer.m_Renderer,SDL_PIXELFORMAT_ARGB8888,SDL_TEXTUREACCESS_TARGET,width,height);
            if(!target||SDL_SetRenderTarget(renderer.m_Renderer,target)!=0)return 24;
            QImage bg(width,height,QImage::Format_ARGB32);
            bg.fill(QColor("#628aaf"));
            QPainter p(&bg);MoonHud::prep(p);
            QImage source(qEnvironmentVariable("MOONLINK_WALLPAPER"));
            if(!source.isNull()){
                QImage scaled=source.scaled(bg.size(),Qt::KeepAspectRatioByExpanding,Qt::SmoothTransformation);
                p.drawImage((width-scaled.width())/2,(height-scaled.height())/2,scaled);
            }
            p.setPen(Qt::NoPen);p.setBrush(QColor(26,27,30,208));p.drawRoundedRect(QRectF(1162,838,255,41),20,20);
            MoonHud::text(p,"月桥远程    ·    本地渲染测试    ·    示例数据",1162,838,255,41,12,"#e8eaed");p.end();
            auto f=av_frame_alloc();
            f->width=width;f->height=height;f->format=AV_PIX_FMT_YUV420P;
            f->color_range=AVCOL_RANGE_MPEG;f->colorspace=AVCOL_SPC_BT709;
            if(av_frame_get_buffer(f,32)<0)return 25;
            auto sws=sws_getContext(width,height,AV_PIX_FMT_BGRA,width,height,AV_PIX_FMT_YUV420P,SWS_BILINEAR,nullptr,nullptr,nullptr);
            if(!sws)return 26;
            auto coefficients=sws_getCoefficients(SWS_CS_ITU709);
            sws_setColorspaceDetails(sws,coefficients,1,coefficients,0,0,1<<16,1<<16);
            const uint8_t* src[]={bg.constBits(),nullptr,nullptr,nullptr};
            int lines[]={int(bg.bytesPerLine()),0,0,0};
            if(sws_scale(sws,src,lines,0,height,f->data,f->linesize)!=height)return 27;
            sws_freeContext(sws);
            auto step=[&](int n){
                f->pts=n;
                renderer.renderFrame(f);
                QImage image(width,height,QImage::Format_ARGB32);
                if(SDL_RenderReadPixels(renderer.m_Renderer,nullptr,SDL_PIXELFORMAT_ARGB8888,image.bits(),image.bytesPerLine())!=0)result=28;
                return image;
            };
            auto plain=step(0);
            manager.updateOverlayText(Overlay::OverlayToolbar,"2,1,1,1,0,0,0,0");
            manager.setOverlayState(Overlay::OverlayToolbar,true);
            manager.updateOverlayText(Overlay::OverlayDebug,MoonHud::sample());
            manager.setOverlayState(Overlay::OverlayDebug,true);
            auto shown=step(1);
            if(!shown.save("rendered-frame.png"))result=29;
            auto difference=[](const QImage& a,const QImage& b,QRect area){
                int count=0;
                for(int y=area.top();y<=area.bottom();++y)for(int x=area.left();x<=area.right();++x)
                    if(a.pixel(x,y)!=b.pixel(x,y))++count;
                return count;
            };
            int bar=difference(plain,shown,{400,0,640,113});
            int stats=difference(plain,shown,{10,112,360,380});
            int outside=difference(plain,shown,{660,220,640,410});
            manager.updateOverlayText(Overlay::OverlayToolbar,"-1,1,1,1,0,0,0,1");
            auto dock=step(2);
            if(!dock.save("rendered-dock.png"))result=31;
            int compact=difference(plain,dock,{578,0,284,47});
            int stale=difference(plain,dock,{400,48,640,70});
            int compactStats=difference(plain,dock,{10,46,360,400});
            printf("Compact bar %d, stale %d, stats %d changed pixels\n",compact,stale,compactStats);
            if(compact<6000||stale!=0||compactStats<40000)result=32;
            manager.setOverlayState(Overlay::OverlayToolbar,false);
            manager.setOverlayState(Overlay::OverlayDebug,false);
            auto hidden=step(3);
            int restored=difference(plain,hidden,plain.rect());
            manager.updateOverlayText(Overlay::OverlayStatusUpdate,"Poor connection to PC");
            manager.setOverlayState(Overlay::OverlayStatusUpdate,true);
            auto warning=step(4);
            int warned=difference(plain,warning,{0,815,480,85});
            printf("Video output %s; toolbar %d, stats %d, outside %d, after hide %d, warning %d changed pixels\n",info.name,bar,stats,outside,restored,warned);
            if(bar<20000||stats<40000||outside>0||restored!=0||warned<3000)result=30;
            manager.setOverlayRenderer(nullptr);
            av_frame_free(&f);
            SDL_SetRenderTarget(renderer.m_Renderer,nullptr);
            SDL_DestroyTexture(target);
        }
        Session::s_ActiveSession=nullptr;session.m_Window=nullptr;
        SDL_DestroyWindow(window);SDL_QuitSubSystem(SDL_INIT_VIDEO);
        return result;
    }
};
