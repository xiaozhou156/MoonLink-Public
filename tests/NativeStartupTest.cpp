// SPDX-License-Identifier: GPL-3.0-only
// Standalone Windows test. No screen capture, network or remote input.
#define SDL_MAIN_HANDLED
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include "streaming/moonwindow.h"
#include <cstdio>
#include <stdexcept>

static int checks;
static void check(bool value, const char* reason) {
    ++checks;
    if (!value) throw std::runtime_error(reason);
}
static bool masked(HWND hwnd) {
    DWORD bits = 0;
    return SUCCEEDED(DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, &bits, sizeof(bits))) &&
        (bits & DWM_CLOAKED_APP);
}
static bool caption(HWND hwnd) {
    return (GetWindowLongW(hwnd, GWL_STYLE) & WS_CAPTION) == WS_CAPTION;
}
static void verify(Uint32 mode, bool timeout) {
    SDL_FlushEvents(SDL_FIRSTEVENT, SDL_LASTEVENT);
    auto window = SDL_CreateWindow("MoonLink first frame test", SDL_WINDOWPOS_CENTERED,
            SDL_WINDOWPOS_CENTERED, 640, 360, SDL_WINDOW_RESIZABLE | SDL_WINDOW_ALLOW_HIGHDPI |
            MoonWindowStart::flags(mode != 0));
    check(window != nullptr, "create");
    SDL_SysWMinfo info{};
    SDL_VERSION(&info.version);
    check(SDL_GetWindowWMInfo(window, &info) == SDL_TRUE, "native handle");
    HWND hwnd = info.info.win.window;
    check(!IsWindowVisible(hwnd), "visible too early");
    if (mode) check(!caption(hwnd), "temporary caption on fullscreen startup");

    MoonWindowStart start;
    if (mode == SDL_WINDOW_FULLSCREEN) {
        SDL_DisplayMode current{};
        check(SDL_GetCurrentDisplayMode(SDL_GetWindowDisplayIndex(window), &current) == 0, "current mode");
        check(SDL_SetWindowDisplayMode(window, &current) == 0, "same display mode");
    }
    start.show(window, mode);
    check(start.pending() && masked(hwnd), "must remain out of the compositor");
    check((SDL_GetWindowFlags(window) & SDL_WINDOW_FULLSCREEN_DESKTOP) == mode, "target mode");
    check(caption(hwnd) == !mode, "target border");
    SDL_Event event;
    bool shown = false;
    while (SDL_PollEvent(&event)) {
        if (event.type == SDL_WINDOWEVENT && event.window.event == SDL_WINDOWEVENT_SHOWN) shown = true;
    }
    check(shown, "missing decoder trigger");
    check(masked(hwnd), "still waiting for first frame");
    check(!start.timedOut(SDL_GetTicks()), "premature timeout");
    const auto now = SDL_GetTicks();
    check(start.timedOut(now + MoonWindowStart::MaxWait), "missing slow decoder fallback");
    SDL_Renderer* renderer = nullptr;
    if (!timeout) {
        renderer = SDL_CreateRenderer(window, -1, SDL_RENDERER_ACCELERATED);
        check(renderer != nullptr, "create renderer");
        check(masked(hwnd), "uncovered on renderer initialization");
        SDL_SetRenderDrawColor(renderer, 32, 33, 36, 255);
        check(SDL_RenderClear(renderer) == 0, "initial frame");
        SDL_RenderPresent(renderer);
        MoonWindowStart::frameSubmitted();
        bool ready = false;
        while (SDL_PollEvent(&event)) {
            if (event.type == SDL_USEREVENT && event.user.code == MoonWindowStart::FirstPresent) ready = true;
        }
        check(ready && masked(hwnd), "first Present must wake event thread before reveal");
    }
    if (renderer) SDL_DestroyRenderer(renderer);
    if (mode) {
        MoonWindowStart::changeMode(window, 0);
        SDL_PumpEvents();
        check(!(SDL_GetWindowFlags(window) & SDL_WINDOW_BORDERLESS), "windowed mode is resizable");
        check(caption(hwnd), "windowed caption restored");
    }
    // Keep unattended runs from putting synthetic video over the user's desktop.
    SDL_HideWindow(window);
    check(start.reveal(window) && !start.pending() && !masked(hwnd), "release compositor mask");
    check(start.reveal(window) && !start.timedOut(now + 2000), "renderer reset is idempotent");
    SDL_DestroyWindow(window);
    printf("PASS startup mode=%u trigger=%s\n", mode, timeout ? "timeout" : "present");
}
int main() {
    SDL_SetMainReady();
    try {
        check(SDL_Init(SDL_INIT_VIDEO) == 0, "init video");
        check(MoonWindowStart::localInput(SDL_KEYDOWN) && MoonWindowStart::localInput(SDL_FINGERDOWN) &&
            MoonWindowStart::localInput(SDL_MOUSEBUTTONUP) && MoonWindowStart::localInput(SDL_CONTROLLERBUTTONDOWN),
            "input fenced while waiting");
        check(!MoonWindowStart::localInput(SDL_QUIT) && !MoonWindowStart::localInput(SDL_WINDOWEVENT) &&
            !MoonWindowStart::localInput(SDL_USEREVENT), "escape, window and renderer events still work");
        verify(0, false);
        verify(SDL_WINDOW_FULLSCREEN_DESKTOP, false);
        verify(SDL_WINDOW_FULLSCREEN, false);
        verify(SDL_WINDOW_FULLSCREEN_DESKTOP, true);
        SDL_Quit();
        printf("PASS native stream startup, %d checks\n", checks);
        return 0;
    } catch(const std::exception& ex) {
        fprintf(stderr, "FAIL %s (%s)\n", ex.what(), SDL_GetError());
        SDL_Quit();
        return 1;
    }
}
