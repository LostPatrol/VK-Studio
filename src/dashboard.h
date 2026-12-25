#pragma once
#include "render.h"
#include <memory>
#include <string>

static void snapshot(const wchar_t* name,const void* pixels){
    BITMAPINFOHEADER b{};
    b.biSize=sizeof b;b.biWidth=480;b.biHeight=-480;b.biPlanes=1;b.biBitCount=32;
    BITMAPFILEHEADER f{};
    f.bfType=0x4d42;f.bfOffBits=sizeof b+sizeof f;f.bfSize=f.bfOffBits+480*480*4;
    FILE* out=nullptr;
    if(_wfopen_s(&out,name,L"wb")) throw "cannot save snapshot";
    bool ok=fwrite(&f,sizeof f,1,out) && fwrite(&b,sizeof b,1,out) && fwrite(pixels,480*480*4,1,out);
    if(fclose(out) || !ok) throw "incomplete snapshot";
}
static ULONGLONG modified(const wchar_t* path){
    WIN32_FILE_ATTRIBUTE_DATA a{};
    if(!GetFileAttributesExW(path,GetFileExInfoStandard,&a)) return 0;
    return (ULONGLONG(a.ftLastWriteTime.dwHighDateTime)<<32)|a.ftLastWriteTime.dwLowDateTime;
}
static int dashboard(const wchar_t* path,int seconds,bool physical,const wchar_t* output,HANDLE stop,bool* startupReady=nullptr){
    using Engine=std::unique_ptr<void,decltype(&vk_close)>;
    Engine active(nullptr,vk_close);
    Connection link(startupReady,physical && !seconds);
    ULONGLONG stamp=0,check=0,begin=0,due=0,nextLog=0;
    unsigned frames=0,late=0;
    int prevPage=-1;
    wchar_t error[512]{};
    SetConsoleOutputCP(CP_UTF8);
    for(;;){
        if(WaitForSingleObject(stop,0)!=WAIT_TIMEOUT) break;
        auto tick=GetTickCount64();
        if(begin && seconds && tick-begin>=seconds*1000ULL) break;
        if(physical && active && link.resumeIfNeeded(stop)) due=GetTickCount64();
        const void* pixels=nullptr;
        int page=0,period=0;
        if(tick>=check){
            check=tick+500;
            auto changed=modified(path);
            if(!active || changed!=stamp){
                Engine candidate(vk_open(path,nullptr,-1,error),vk_close);
                if(candidate) period=vk_draw(candidate.get(),&pixels,&page,error);
                if(period<=0){
                    fprintf(stderr,"Theme rejected: %ls\n",error);
                    if(!active){
                        if(physical) lcdWideError("theme rejected",error);
                        return 4;
                    }
                    pixels=nullptr;
                }else{
                    active.swap(candidate);
                    puts("Theme loaded");
                    if(!begin){
                        if(physical) link.connect();
                        begin=GetTickCount64();
                    }
                    due=GetTickCount64();
                }
                stamp=changed;
            }
        }
        if(!pixels) period=vk_draw(active.get(),&pixels,&page,error);
        if(period<1){
            if(physical) lcdWideError("render failed",error);
            fprintf(stderr,"Render error: %ls\n",error);
            return 5;
        }
        convert(static_cast<const Pixel*>(pixels));
        if(physical && !link.send(stop)){
            due=GetTickCount64();
            continue;
        }
        ++frames;
        auto now=GetTickCount64();
        if(now>=nextLog || page!=prevPage){
            double m[7]{};vk_values(active.get(),m);
            printf("t=%llu page=%d frames=%u CPU=%.1fC/%.1f%% GPU=%.1fC/%.1f%% RAM=%.1f%% (%.1f/%.1f GiB)\n",
                now-begin,page+1,frames,m[0],m[1],m[2],m[3],m[4],m[5],m[6]);
            prevPage=page;
            auto logPeriod=physical?30000ULL:1000ULL;
            nextLog=begin+((now-begin+100)/logPeriod+1)*logPeriod-100;
        }
        due+=period;
        if(due<=now){late++;due=now+period;}
        auto until=seconds?std::min<ULONGLONG>(due,begin+1000ULL*seconds):due;
        if(output && seconds && due>=begin+1000ULL*seconds) snapshot(output,pixels);
        if(until>now && WaitForSingleObject(stop,DWORD(until-now))!=WAIT_TIMEOUT) break;
    }
    printf("dashboard frames=%u late=%u elapsed=%llu ms\n",frames,late,GetTickCount64()-begin);
    return 0;
}

