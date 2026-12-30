// SPDX-License-Identifier: GPL-3.0-only
#pragma once

// Windows only. Keep the SDL window mapped for DXGI and SDL_WINDOWEVENT_SHOWN,
// but don't composite its temporary decorated size over the connection page.
#include <SDL.h>
#include <SDL_syswm.h>
#include <dwmapi.h>

class MoonWindowStart {
    HWND hwnd = nullptr;
    Uint32 started = 0;
    bool cloaked = false;
    bool transitions = false;

    static HWND handle(SDL_Window* window) {
        SDL_SysWMinfo info{};
        SDL_VERSION(&info.version);
        return SDL_GetWindowWMInfo(window, &info) && info.subsystem == SDL_SYSWM_WINDOWS
            ? info.info.win.window : nullptr;
    }
    static void darkFrame(HWND h) {
        // Uses the numeric IDs so this also builds with the Windows 10 SDK.
        // Unsupported caption attributes are optional on older compositors.
        const BOOL dark = TRUE;
        if (FAILED(DwmSetWindowAttribute(h, 20, &dark, sizeof(dark))))
            DwmSetWindowAttribute(h, 19, &dark, sizeof(dark));
        const COLORREF charcoal = RGB(32, 33, 36);
        const COLORREF noBorder = 0xfffffffe; // DWMWA_COLOR_NONE
        DwmSetWindowAttribute(h, 34, &noBorder, sizeof(noBorder));
        DwmSetWindowAttribute(h, 35, &charcoal, sizeof(charcoal));
    }
    void restoreTransitions() {
        if (transitions) {
            const BOOL off = FALSE;
            DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, &off, sizeof(off));
            transitions = false;
        }
    }
public:
    static constexpr Sint32 FirstPresent = 106;
    static constexpr Uint32 MaxWait = 1000;
    static Uint32 flags(bool fullscreen) {
        return SDL_WINDOW_HIDDEN | (fullscreen ? SDL_WINDOW_BORDERLESS : 0);
    }
    static void frameSubmitted() {
        SDL_Event event{};
        event.type = SDL_USEREVENT;
        event.user.code = FirstPresent;
        SDL_PushEvent(&event);
    }
    static void changeMode(SDL_Window* window, Uint32 fullscreen) {
        SDL_SetWindowFullscreen(window, fullscreen);
        // A fullscreen launch starts borderless even if DWM isn't available.
        // Bring back the normal resize frame when the user leaves fullscreen.
        if (!fullscreen && (SDL_GetWindowFlags(window) & SDL_WINDOW_BORDERLESS))
            SDL_SetWindowBordered(window, SDL_TRUE);
    }
    void show(SDL_Window* window, Uint32 fullscreen) {
        hwnd = handle(window);
        if (hwnd) {
            darkFrame(hwnd);
            const BOOL on = TRUE;
            transitions = SUCCEEDED(DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, &on, sizeof(on)));
            cloaked = SUCCEEDED(DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, &on, sizeof(on)));
        }
        if (fullscreen) changeMode(window, fullscreen);
        SDL_ShowWindow(window);
        if (fullscreen && !(SDL_GetWindowFlags(window) & SDL_WINDOW_FULLSCREEN))
            SDL_SetWindowBordered(window, SDL_TRUE);

        // Before creating a swap chain there is no video surface to clear.
        // A black backing avoids the default white fill on the fallback path.
        if (hwnd) {
            RECT area{};
            if (GetClientRect(hwnd, &area)) {
                HDC dc = GetDC(hwnd);
                if (dc) {
                    FillRect(dc, &area, (HBRUSH)GetStockObject(BLACK_BRUSH));
                    ReleaseDC(hwnd, dc);
                }
            }
        }
        started = SDL_GetTicks();
        if (!cloaked) restoreTransitions();
    }
    bool pending() const { return cloaked; }
    Uint32 elapsed(Uint32 now) const { return now - started; }
    bool timedOut(Uint32 now) const { return cloaked && elapsed(now) >= MaxWait; }

    // Run only on the event thread, never in Present() or under a renderer lock.
    bool reveal(SDL_Window* window) {
        if (!cloaked) return true;
        HWND current = handle(window);
        if (current && current != hwnd) {
            // A renderer may have recreated the native window.
            hwnd = current;
            darkFrame(hwnd);
        }
        const BOOL off = FALSE;
        if (FAILED(DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, &off, sizeof(off)))) {
            DWORD state = 0;
            if (FAILED(DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, &state, sizeof(state))) ||
                    (state & DWM_CLOAKED_APP)) return false;
        }
        cloaked = false;
        restoreTransitions();
        return true;
    }
    static bool localInput(Uint32 type) {
        return (type >= SDL_KEYDOWN && type <= SDL_TEXTINPUT) ||
               (type >= SDL_MOUSEMOTION && type <= SDL_MOUSEWHEEL) ||
               (type >= SDL_FINGERDOWN && type <= SDL_FINGERMOTION) ||
               (type >= SDL_CONTROLLERAXISMOTION && type <= SDL_CONTROLLERBUTTONUP) ||
               (type >= SDL_CONTROLLERTOUCHPADDOWN && type <= SDL_CONTROLLERSENSORUPDATE);
    }
};
