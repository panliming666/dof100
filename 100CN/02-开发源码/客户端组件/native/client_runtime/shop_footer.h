#pragma once
#pragma comment(lib,"gdi32.lib")

// 38.9.12: UI_HOVER 2099 (charge) and 2102 (membership) enter a provider
// dialog that this distribution does not include. Only consume the click
// inside the game's own shop. No background capture, timers or global input.
namespace ShopFooter {
struct Layout {
    int width, height;
    int X(int n) const { return width/2 + MulDiv(n-600,height,750); }
    int Y(int n) const { return MulDiv(n,height,750); }
    bool Button(int x,int y) const {
        if (height<600 || width*5<height*8 || width>height*2) return false;
        return y>=Y(670) && y<Y(728) &&
            ((x>=X(853) && x<X(958)) || (x>=X(962) && x<X(1067)));
    }
};

// Match the paired amber/red gradients and the dark wallet panel. The
// same coordinates contain normal HUD buttons in town. Fail open on a
// missing surface, a different skin or a nonstandard shop layout.
template<class Pixel> inline bool Shop(Pixel at)
{
    auto gold=[](COLORREF c) {
        return c!=CLR_INVALID && GetRValue(c)>108 && GetRValue(c)>GetGValue(c)+24 &&
            GetGValue(c)>61 && GetGValue(c)>GetBValue(c)+35;
    };
    auto red=[](COLORREF c) {
        return c!=CLR_INVALID && GetRValue(c)>115 && GetRValue(c)>GetGValue(c)+76 &&
            GetBValue(c)<85;
    };
    auto dark=[](COLORREF c) {
        return c!=CLR_INVALID && GetRValue(c)<42 && GetGValue(c)<62 &&
            GetBValue(c)<75 && GetBValue(c)>=GetRValue(c);
    };
    return dark(at(622,679)) && dark(at(555,713)) &&
        (gold(at(862,681))+gold(at(864,717))+gold(at(949,716))>=2) &&
        (red(at(973,681))+red(at(969,716))+red(at(1058,716))>=2);
}

inline bool Consume(HWND window,UINT message,LPARAM point)
{
    static thread_local bool pressed=false;
    if(message==WM_KILLFOCUS || message==WM_CANCELMODE || message==WM_CAPTURECHANGED)
        pressed=false;
    if(message==WM_LBUTTONUP) {
        bool release=pressed;pressed=false;return release;
    }
    if(message!=WM_LBUTTONDOWN && message!=WM_LBUTTONDBLCLK)return false;
    pressed=false;
    RECT r{};
    if(window!=GetForegroundWindow() || !GetClientRect(window,&r))return false;
    Layout layout{int(r.right),int(r.bottom)};
    if(!layout.Button(short(LOWORD(point)),short(HIWORD(point))))return false;
    HDC dc=GetDC(window);
    if(!dc)return false;
    pressed=Shop([&](int x,int y){return GetPixel(dc,layout.X(x),layout.Y(y));});
    ReleaseDC(window,dc);
    return pressed;
}
}
