#include "sample.h"
#include "startup_retry.h"
#include "panel.h"
#include <algorithm>
#include <cstdlib>
#include <optional>

#include <emmintrin.h>

static Frame frame;
struct Pixel { BYTE b,g,r,x; };

static void convert(const Pixel* src) {
    auto dst=frame.data()+8;
    // SSE2 is part of x64. Eight BGRA pixels give four UYVY pairs.
    // Y fits unsigned 16 bits. U and V need signed 32-bit pair sums.
    static_assert(sizeof(Pixel)==4);
    const auto mask=_mm_set1_epi32(255);
    for(int i=0;i<480*480;i+=8){
        auto lo=_mm_loadu_si128(reinterpret_cast<const __m128i*>(src+i));
        auto hi=_mm_loadu_si128(reinterpret_cast<const __m128i*>(src+i+4));
        auto channel=[&](int shift){
            return _mm_packs_epi32(_mm_and_si128(_mm_srli_epi32(lo,shift),mask),
                                   _mm_and_si128(_mm_srli_epi32(hi,shift),mask));
        };
        auto b=channel(0),g=channel(8),r=channel(16);
        auto y=_mm_add_epi16(_mm_mullo_epi16(r,_mm_set1_epi16(66)),_mm_set1_epi16(128+16*256));
        y=_mm_add_epi16(y,_mm_mullo_epi16(g,_mm_set1_epi16(129)));
        y=_mm_add_epi16(y,_mm_mullo_epi16(b,_mm_set1_epi16(25)));
        auto chroma=[&](short cr,short cg,short cb){
            auto c=_mm_madd_epi16(r,_mm_set1_epi16(cr));
            c=_mm_add_epi32(c,_mm_madd_epi16(g,_mm_set1_epi16(cg)));
            c=_mm_add_epi32(c,_mm_madd_epi16(b,_mm_set1_epi16(cb)));
            return _mm_srli_epi32(_mm_add_epi32(c,_mm_set1_epi32(256+128*512)),9);
        };
        auto uv=_mm_packs_epi32(chroma(-38,-74,112),chroma(112,-94,-18));
        uv=_mm_unpacklo_epi16(uv,_mm_srli_si128(uv,8));
        auto uyvy=_mm_or_si128(uv,_mm_and_si128(y,_mm_set1_epi16(-256)));
        _mm_storeu_si128(reinterpret_cast<__m128i*>(dst),uyvy);
        dst+=16;
    }
    memcpy(frame.data(),header.data(),8);
    memcpy(dst,trailer.data(),8);
}

class Card {
    HDC dc=CreateCompatibleDC(nullptr);
    HBITMAP bitmap=nullptr;
    HGDIOBJ prev=nullptr;
    Pixel* pixels=nullptr;
    HFONT small=nullptr, large=nullptr, mid=nullptr;
    static HFONT font(int size,int weight) {
        return CreateFontW(-size,0,0,0,weight,FALSE,FALSE,FALSE,DEFAULT_CHARSET,
            OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,ANTIALIASED_QUALITY,DEFAULT_PITCH,L"Segoe UI");
    }
    void rect(int x,int y,int w,int h,COLORREF c){
        RECT r{x,y,x+w,y+h};
        SetDCBrushColor(dc,c);
        FillRect(dc,&r,static_cast<HBRUSH>(GetStockObject(DC_BRUSH)));
    }
    void label(int y,HFONT f,COLORREF c,const wchar_t* s) {
        SetTextColor(dc,c);
        auto old=SelectObject(dc,f);
        TextOutW(dc,240,y,s,int(wcslen(s)));
        SelectObject(dc,old);
    }
public:
    Card(){
        BITMAPINFO info{};
        auto& b=info.bmiHeader;
        b.biSize=sizeof b; b.biWidth=480; b.biHeight=-480; b.biPlanes=1; b.biBitCount=32;
        bitmap=CreateDIBSection(dc,&info,DIB_RGB_COLORS,reinterpret_cast<void**>(&pixels),nullptr,0);
        if(!dc || !bitmap) throw "GDI allocation";
        prev=SelectObject(dc,bitmap);
        SetTextAlign(dc,TA_TOP|TA_CENTER);
        SetBkMode(dc,TRANSPARENT);
        small=font(21,600); mid=font(35,600); large=font(112,700);
        if(!small || !mid || !large) throw "font creation";
    }
    ~Card(){
        SelectObject(dc,prev); DeleteObject(bitmap); DeleteDC(dc);
        DeleteObject(small); DeleteObject(mid); DeleteObject(large);
    }
    void draw(bool hold,int milli) {
        constexpr COLORREF white=RGB(244,249,255), accent=RGB(80,227,206), muted=RGB(151,175,205);
        rect(0,0,480,480,RGB(255,255,255));
        rect(2,2,476,476,RGB(9,17,31));
        rect(12,12,36,36,RGB(255,0,0)); rect(432,12,36,36,RGB(0,255,0));
        rect(12,432,36,36,RGB(0,0,255)); rect(432,432,36,36,RGB(255,255,0));
        label(18,small,muted,L"\u2191  TOP    /    480 \u00D7 480");
        label(93,mid,accent,hold?L"STATIC TEST":L"CPU   /   TEMP");
        wchar_t value[48]=L"--";
        if(hold) wcscpy_s(value,L"HOLD");
        else if(milli>0) swprintf_s(value,L"%.1f\u00B0C",milli*0.001);
        label(142,large,white,value);
        for(int i=0;i<16;i++) {
            int gray=i*17;
            rect(48+i*24,304,24,16,RGB(gray,gray,gray));
        }
        for(int i=0;i<96;i++) rect(48+i*4,334,2,14,white);
        if(hold) label(374,mid,white,L"CACHED FRAME");
        else{
            SYSTEMTIME t; GetLocalTime(&t);
            swprintf_s(value,L"%02u : %02u : %02u",t.wHour,t.wMinute,t.wSecond);
            label(374,mid,white,value);
        }
        label(438,small,muted,hold?L"MCVKA05":L"CPU TEMPERATURE");
        GdiFlush();
        convert(pixels);
    }
    void preview(){
        BITMAPFILEHEADER fh{};
        BITMAPINFOHEADER bh{};
        fh.bfType=0x4d42; fh.bfOffBits=sizeof fh+sizeof bh; fh.bfSize=fh.bfOffBits+480*480*4;
        bh.biSize=sizeof bh; bh.biWidth=480; bh.biHeight=-480; bh.biPlanes=1; bh.biBitCount=32;
        FILE* f=nullptr;
        if(fopen_s(&f,"preview.bmp","wb")) throw "preview file";
        fwrite(&fh,sizeof fh,1,f); fwrite(&bh,sizeof bh,1,f); fwrite(pixels,4,480*480,f);
        if(fclose(f)) throw "write preview";
        if(memcmp(frame.data(),header.data(),8) || memcmp(frame.data()+460808,trailer.data(),8))
            throw "invalid framing";
        const BYTE red[]{90,82,240,82}, white[]{128,235,128,235};
        if(memcmp(frame.data()+8,white,4) || memcmp(frame.data()+8+2*(480*20+20),red,4))
            throw "UYVY mismatch";
    }
};

// The two Windows clocks differ by suspend time. No hidden window or
// polling thread is needed on this S3 system.
static ULONGLONG suspendedMs(){
    ULONGLONG active=0;
    QueryUnbiasedInterruptTime(&active);
    auto ticks=GetTickCount64();
    return ticks>active/10000 ? ticks-active/10000 : 0;
}

class Connection {
    std::optional<Panel> panel;
    ULONGLONG slept=suspendedMs();
    unsigned sent=0;
    ULONGLONG lastRecovery=0;
    bool* startupReady;
public:
    explicit Connection(bool* ready=nullptr):startupReady(ready){}
    void connect(){
        panel.emplace();
        panel->probe();
        panel->start();
        sent=0;
    }
    bool resumeIfNeeded(HANDLE stop,bool failed=false) {
        auto now=suspendedMs();
        if(now<=slept+250 && !failed) return false;
        if(failed && lastRecovery && GetTickCount64()-lastRecovery<30000)
            throw "repeated USB failure after reconnect";
        // Windows may complete an outstanding bulk transfer with an error
        // before the next frame can observe the change in suspend time.
        printf("RECONNECT: sleep_ms=%llu transfer_failed=%d\n",now>slept?now-slept:0,failed);
        slept=now;
        panel.reset();
        for(int i=0;i<12;i++){
            if(WaitForSingleObject(stop,1000)!=WAIT_TIMEOUT) throw "stopped during resume";
            if(mythRunning()) throw "MythCool started";
            try {
                panel.emplace();
                panel->probe();
            } catch(const char* error) {
                printf("Waiting for panel: %s\n",error);
                panel.reset();
                continue;
            }
            // Once identified, initialize only once. Never retry a partial
            // hardware configuration or reset the composite USB device.
            panel->start();
            sent=0;
            slept=suspendedMs();
            lastRecovery=GetTickCount64();
            return true;
        }
        throw "panel unavailable after resume";
    }
    bool send(HANDLE stop){
        if(sent%10==0 && mythRunning()) throw "MythCool started";
        try {
            panel->send(frame,sent);
        } catch(const char* error) {
            printf("USB: %s, dropping unconfirmed frame\n",error);
            if(startupReady && !*startupReady) throw;
            resumeIfNeeded(stop,true);
            return false;
        }
        ++sent;
        if(sent==1){
            if(startupReady) *startupReady=true;
            puts("First frame accepted");
        }
        return true;
    }
};

#include "dashboard.h"

int wmain(int argc,wchar_t** argv) try {
    setvbuf(stdout,nullptr,_IONBF,0);
    constexpr auto eventName=L"Local\\VK.LCD.Stop.v1";
    if(argc==2 && !wcscmp(argv[1],L"stop")){
        HANDLE e=OpenEventW(EVENT_MODIFY_STATE,FALSE,eventName);
        if(!e) return 1;
        BOOL stopped=SetEvent(e);
        CloseHandle(e);
        return stopped?0:1;
    }
    bool run=argc>=3 && !wcscmp(argv[1],L"run");
    bool bench=argc>=4 && !wcscmp(argv[1],L"bench");
    if(run || bench){
        if(argc>(run?4:5)) return 2;
        wchar_t* end=nullptr;
        bool startup=run && argc==4 && !wcscmp(argv[3],L"--startup");
        long n=argc>=4 && !startup?wcstol(argv[3],&end,10):0;
        if((end && (*end || end==argv[3])) || n<0 || n>86400 || (!run && !n)) return 2;
        HANDLE stop=CreateEventW(nullptr,TRUE,FALSE,run?eventName:nullptr);
        if(!stop || (run && GetLastError()==ERROR_ALREADY_EXISTS)) throw "another LCD session";
        if(startup){
            int code=retryStartup([&](bool& ready){
                if(WaitForSingleObject(stop,0)!=WAIT_TIMEOUT) return 0;
                if(mythRunning()) return 1;
                try{return dashboard(argv[2],0,true,nullptr,stop,&ready);}
                catch(const char* reason){fprintf(stderr,"LCD: %s\n",reason);return 1;}
            },[&](uint64_t ms){
                return WaitForSingleObject(stop,DWORD(ms))!=WAIT_TIMEOUT;
            },GetTickCount64);
            CloseHandle(stop);
            return code;
        }
        if(run && mythRunning()) throw "Exit MythCool before accessing LCD";
        int result=dashboard(argv[2],n,run,argc==5?argv[4]:nullptr,stop);
        CloseHandle(stop);return result;
    }
    Reader cpu;
    if(argc==2 && !wcscmp(argv[1],L"preview")){
        Card c;
        c.draw(false,cpu.read());
        c.preview();
        puts("frame test passed");
        return 0;
    }
    if(argc==2 && !wcscmp(argv[1],L"probe")){
        Panel panel; panel.probe(); return 0;
    }
    if((argc!=4 && argc!=5) || wcscmp(argv[1],L"test")){
        puts("vk-lcd run theme.json [seconds] | bench theme.json seconds [snapshot.bmp]");
        puts("vk-lcd preview | probe | test <static-seconds> <live-seconds> [static-period-ms] | stop"); return 2;
    }
    auto duration=[](const wchar_t* s){
        wchar_t* end=nullptr; long n=wcstol(s,&end,10);
        if(end==s || *end || n<0 || n>7200) throw "invalid duration";
        return int(n);
    };
    int hold=duration(argv[2]), live=duration(argv[3]);
    int period=argc==5 ? duration(argv[4]) : 2000;
    if(period<1000 || period>5000) throw "static period must be 1000..5000 ms";
    if(!hold && !live) return 2;
    HANDLE stop=CreateEventW(nullptr,TRUE,FALSE,eventName);
    if(!stop || GetLastError()==ERROR_ALREADY_EXISTS) throw "another LCD session";
    Connection link;
    unsigned frames=0, missing=0, late=0;
    if(hold){
        // A single write reverts to the factory logo. Keep just the encoded
        // frame, releasing the drawing surface and fonts before the first wait.
        { Card card; card.draw(true,-1); }
        link.connect();
        auto begin=GetTickCount64(), end=begin+1000ULL*hold;
        printf("STATIC: cached frame, %d s, period %d ms\n",hold,period);
        const unsigned sends=(hold*1000u+period-1)/period;
        while(frames<sends){
            if(link.resumeIfNeeded(stop)){
                begin=GetTickCount64()-ULONGLONG(frames)*period;
                end=begin+1000ULL*hold;
            }
            if(!link.send(stop)){
                begin=GetTickCount64()-ULONGLONG(frames)*period;
                end=begin+1000ULL*hold;
                continue;
            }
            ++frames;
            auto next=(std::min)(end,begin+ULONGLONG(frames)*period);
            auto now=GetTickCount64();
            if(next<=now){
                ++late;
                printf("STATIC late by %llu ms at frame %u\n",now-next,frames);
                if(frames==sends) break;
                begin=now-ULONGLONG(frames-1)*period;
                end=begin+1000ULL*hold;
                next=now+period;
            }
            if(WaitForSingleObject(stop,DWORD(next-now))!=WAIT_TIMEOUT) return 0;
        }
        printf("STATIC DONE: frames=%u late=%u\n",frames,late);
        if(!live){CloseHandle(stop);return 0;}
    }
    Card c;
    if(!hold) link.connect();
    auto start=GetTickCount64();
    auto base=start;
    for(int i=0;i<live;i++){
        bool resumed=link.resumeIfNeeded(stop);
        if(resumed) base=GetTickCount64()-1000ULL*i;
        int t=cpu.read();
        if(t<0) ++missing;
        c.draw(false,t);
        if(!link.send(stop)){
            base=GetTickCount64()-1000ULL*i;
            t=cpu.read();
            c.draw(false,t);
            if(!link.send(stop)) throw "first USB frame after recovery failed";
            resumed=true;
        }
        ++frames;
        if(resumed || i%60==0) printf("LIVE %d s: %d mC, frames=%u, missing=%u\n",i,t,frames,missing);
        auto end=base+1000ULL*(i+1),now=GetTickCount64();
        if(end<=now){
            // A delayed USB completion is still a confirmed frame. Rebase
            // instead of exiting or sending a burst of obsolete samples.
            ++late;
            printf("LIVE late by %llu ms at frame %u\n",now-end,frames);
            base=now-1000ULL*i;
            end=now+1000;
        }
        if(WaitForSingleObject(stop,DWORD(end-now))!=WAIT_TIMEOUT) break;
    }
    printf("DONE: frames=%u missing=%u late=%u live_ms=%llu\n",frames,missing,late,GetTickCount64()-start);
    CloseHandle(stop);
    return missing ? 3 : 0;
} catch(const char* reason){
    fprintf(stderr,"LCD: %s\n",reason);
    return 1;
}


