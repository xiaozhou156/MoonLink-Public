#include "overlaymanager.h"
#include "moonhud.h"

using namespace Overlay;

OverlayManager::OverlayManager() : m_Renderer(nullptr)
{

}
OverlayManager::~OverlayManager()
{
    for(auto& o:m_Overlays)if(o.surface)SDL_FreeSurface(o.surface);
}

bool OverlayManager::isOverlayEnabled(OverlayType type)
{
    return m_Overlays[type].enabled;
}

char* OverlayManager::getOverlayText(OverlayType type)
{
    return m_Overlays[type].text;
}

void OverlayManager::updateOverlayText(OverlayType type, const char* text)
{
    std::lock_guard<std::mutex> guard(m_Updates);
    const bool previousDock=type==OverlayToolbar&&QByteArray(m_Overlays[type].text).endsWith(",1");
    SDL_utf8strlcpy(m_Overlays[type].text, text, sizeof(m_Overlays[0].text));
    setOverlayTextUpdated(type);
    if(type==OverlayToolbar&&m_Overlays[type].enabled&&m_Overlays[OverlayDebug].enabled&&
       previousDock!=QByteArray(m_Overlays[type].text).endsWith(",1"))notifyOverlayUpdated(OverlayDebug);
}

int OverlayManager::getOverlayMaxTextLength()
{
    return sizeof(m_Overlays[0].text);
}

int OverlayManager::getOverlayFontSize(OverlayType type)
{
    return m_Overlays[type].fontSize;
}

SDL_Surface* OverlayManager::getUpdatedOverlaySurface(OverlayType type)
{
    // If a new surface is available, return it. If not, return nullptr.
    // Caller must free the surface on success.
    return (SDL_Surface*)SDL_AtomicSetPtr((void**)&m_Overlays[type].surface, nullptr);
}

void OverlayManager::setOverlayTextUpdated(OverlayType type)
{
    // Only update the overlay state if it's enabled. If it's not enabled,
    // the renderer has already been notified by setOverlayState().
    if (m_Overlays[type].enabled) {
        notifyOverlayUpdated(type);
    }
}

void OverlayManager::setOverlayState(OverlayType type, bool enabled)
{
    std::lock_guard<std::mutex> guard(m_Updates);
    bool stateChanged = m_Overlays[type].enabled != enabled;

    m_Overlays[type].enabled = enabled;

    if (stateChanged) {
        if (!enabled) {
            // Set the text to empty string on disable
            m_Overlays[type].text[0] = 0;
        }

        notifyOverlayUpdated(type);
        if (type==OverlayToolbar && m_Overlays[OverlayDebug].enabled)notifyOverlayUpdated(OverlayDebug);
    }
}

SDL_Color OverlayManager::getOverlayColor(OverlayType type)
{
    return m_Overlays[type].color;
}

void OverlayManager::setOverlayRenderer(IOverlayRenderer* renderer)
{
    std::lock_guard<std::mutex> guard(m_Updates);
    m_Renderer = renderer;
    if(renderer) {
        for(int i=0;i<OverlayMax;++i)if(m_Overlays[i].enabled)notifyOverlayUpdated(OverlayType(i));
    }
}

void OverlayManager::notifyOverlayUpdated(OverlayType type)
{
    if (m_Renderer == nullptr) {
        return;
    }

    SDL_Surface* surface=nullptr;
    if(m_Overlays[type].enabled){
        auto contents=QString::fromUtf8(m_Overlays[type].text);
        QImage im=type==OverlayToolbar?MoonHud::bar(contents):
                  type==OverlayDebug?MoonHud::stats(contents,m_Overlays[OverlayToolbar].enabled,
                               QByteArray(m_Overlays[OverlayToolbar].text).endsWith(",1")):MoonHud::status(contents);
        surface=SDL_CreateRGBSurfaceWithFormat(0,im.width(),im.height(),32,SDL_PIXELFORMAT_ARGB8888);
        if(!surface)return;
        for(int y=0;y<im.height();y++)
            memcpy((Uint8*)surface->pixels+surface->pitch*y,im.constScanLine(y),4*im.width());
        SDL_SetSurfaceBlendMode(surface,SDL_BLENDMODE_BLEND);
    }
    auto oldSurface=(SDL_Surface*)SDL_AtomicSetPtr((void**)&m_Overlays[type].surface,surface);
    m_Renderer->notifyOverlayUpdated(type);
    if(oldSurface)SDL_FreeSurface(oldSurface);
}
