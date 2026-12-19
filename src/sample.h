#pragma once
#include <windows.h>
#include <cstdint>

constexpr auto sampleName = L"Local\\VK.Tctl.v1";
constexpr auto stopName = L"Local\\VK.Tctl.stop.v1";
// One aligned x64 store publishes the timestamp and millidegrees together.
constexpr uint64_t packSample(DWORD tick, int milli) {
    return (uint64_t(tick) << 32) | uint32_t(milli);
}
constexpr int temperature(uint64_t sample, DWORD now) {
    int t = int(uint32_t(sample));
    return now - DWORD(sample >> 32) <= 3000 && t > 0 && t <= 115000 ? t : -1;
}
static_assert(temperature(packSample(0xfffffff0,42500),30)==42500);
static_assert(temperature(packSample(1,42500),3002)==-1);
static_assert(temperature(packSample(100,-1),100)==-1);

// Keep the original temperature word at offset zero for existing readers.
constexpr int powerMilli(uint64_t sample,DWORD now){
    int value=int(uint32_t(sample));
    return now-DWORD(sample>>32)<=3000 && value>0 && value<=3000000?value:-1;
}
class Reader {
    HANDLE map=nullptr;
    const volatile uint64_t* view=nullptr;
public:
    int read(int* power=nullptr) {
        if(power) *power=-1;
        if(!view) {
            map=OpenFileMappingW(FILE_MAP_READ,FALSE,sampleName);
            if(!map) return -1;
            view=static_cast<const volatile uint64_t*>(MapViewOfFile(map,FILE_MAP_READ,0,0,16));
            if(!view) {CloseHandle(map);map=nullptr;return -1;}
        }
        auto sample=*view;
        auto now=GetTickCount();
        if(power) *power=powerMilli(view[1],now);
        int t=temperature(sample,now);
        if(t<0) disconnect();
        return t;
    }
    void disconnect(){
        if(view) UnmapViewOfFile((const void*)view);
        if(map) CloseHandle(map);
        map=nullptr; view=nullptr;
    }
    ~Reader(){disconnect();}
};



