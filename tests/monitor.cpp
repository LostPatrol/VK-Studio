#include <windows.h>
#include <winternl.h>
#include <d3dkmthk.h>
#include <cstdio>
#include <cassert>
#include "../src/cpu_sensor.h"
#include "../src/energy.h"

static_assert(selectSensor(true,false,0x00b40f40,0)==Sensor::amd);
static_assert(selectSensor(true,false,0x00800f11,0)==Sensor::amd);
static_assert(selectSensor(true,false,0x00a20f10,0)==Sensor::amd);
static_assert(selectSensor(true,false,0x00600f00,0)==Sensor::none);
static_assert(selectSensor(false,true,0x90672,64)==Sensor::intel);
static_assert(selectSensor(false,true,0x90672,1)==Sensor::none);
static_assert(selectSensor(false,false,0x90672,64)==Sensor::none);
static_assert(intelTemperature(0x80190000,100)==75000);
static_assert(intelTemperature(0x00190000,100)==-1);
static_assert(intelTemperature(0xffffffff,100)==-1);
static_assert(intelTemperature(0x807f0000,100)==-1);

int enumerations=0,infoCalls=0,statsCalls=0,nodeCalls=0;
static NTSTATUS countQuery(D3DKMT_QUERYSTATISTICS* q){
    ++statsCalls;
    if(q->Type==D3DKMT_QUERYSTATISTICS_NODE) ++nodeCalls;
    return D3DKMTQueryStatistics(q);
}
#define D3DKMTEnumAdapters2(p) (++enumerations,::D3DKMTEnumAdapters2(p))
#define D3DKMTQueryAdapterInfo(p) (++infoCalls,::D3DKMTQueryAdapterInfo(p))
#define D3DKMTQueryStatistics(p) countQuery(p)
#include "../src/metrics.h"
static_assert(GpuRank{3,4}.better({1,8}));
static_assert(GpuRank{2,16}.better({2,8}));
static_assert(!GpuRank{2,16}.better({2,16}));

static_assert(powerMilli(packSample(10,212345),30)==212345);
static_assert(powerMilli(packSample(10,212345),3011)==-1);
static_assert(powerMilli(packSample(10,-1),12)==-1);
static void checkEngineCounter(){
    constexpr ULONGLONG second=10000000;
    EngineCounter counter;
    assert(counter.update(-5499722676LL,second)<0);
    assert(counter.update(-5491955522LL,second)==100.*7767154/second);
    counter={}; // Failed node query or adapter close.
    assert(counter.update(-1,second)<0);
    assert(counter.update(2499999,second)==25.);
    assert(counter.update(2499999,second)==0.);
    assert(counter.update(0,second)<0);
    assert(counter.update(second,second)==100.);
    assert(counter.update(2*second,0)<0);
    assert(counter.update(3*second,4*second)<0);
    assert(counter.update(3*second+5000000,second)==50.);
    assert(counter.update(INT64_MIN,second)<0);
    assert(counter.update(INT64_MAX,second)<0);
    assert(counter.update(-5000000000LL,second)<0);
    assert(counter.update(0,second)<0);
    assert(counter.update(1000000,second)==10.);
    puts("PASS signed engine counters, resets, gaps and reconnect baseline");
}
int main(){
    checkEngineCounter();
    PackageEnergy e;
    assert(!e.init(0) && !e.init(UINT64_MAX));
    assert(e.init(16<<8));
    assert(e.milliwatts(0xffff0000u,10000000)==-1);
    assert(e.milliwatts(99u<<16,20000000)==100000);
    assert(e.milliwatts(149u<<16,25000000)==100000);
    assert(e.milliwatts(150u<<16,90000000)==-1);
    assert(e.milliwatts(0,100000000)==-1);
    e.reset();
    assert(e.milliwatts(100,110000000)==-1);
    assert(e.init(10<<8,true));
    assert(e.milliwatts(10100,120000000)==10240);
    assert(amdOffset("AMD Ryzen 7 2700X")==10000);
    assert(amdOffset("AMD Ryzen Threadripper 1950X")==27000);
    assert(amdOffset("AMD Ryzen 9 9950X")==0);
    Sampler s;
    auto name=s.gpuName();
    printf("CPU %s, GPU %ls\n",CpuBrand{}.name,name.c_str());
    auto first=s.read(true,true,false);
    Sleep(1050);
    auto next=s.read(true,true,false);
    printf("CPU %.1f C %.1f%% GPU %.1f C %.1f%% VRAM %.2f/%.2f GiB\n",
        next.cpuTemp,next.cpuLoad,next.gpuTemp,next.gpuLoad,next.vramUsed,next.vramTotal);
    assert(enumerations==1 && std::isfinite(next.cpuLoad));
    if(!std::isfinite(next.gpuLoad)) return 2;
    assert(first.vramTotal==next.vramTotal || !std::isfinite(first.vramTotal));
    infoCalls=statsCalls=0;
    for(int i=0;i<20;i++) s.read(true,true,false);
    printf("20 samples: enum since start %d, info %d, stats %d\n",enumerations,infoCalls,statsCalls);
    assert(enumerations==1 && infoCalls==20);
    s.read(true,true,true);
    int initCalls=infoCalls;
    Sleep(1040);
    auto current=s.read(true,true,true);
    printf("Power CPU %.3f W, GPU %.3f W, WDDM info queries per sample %d\n",
        current.cpuPower,current.gpuPower,infoCalls-initCalls);
    assert(enumerations==1 && infoCalls-initCalls<=1);
    assert(std::isfinite(current.gpuLoad));
    assert(std::isnan(s.read(true,true,false).gpuPower));
    int beforeStats=statsCalls,beforeInfo=infoCalls;
    auto wattsOnly=s.read(false,false,true);
    assert(statsCalls==beforeStats && infoCalls==beforeInfo && enumerations==1);
    assert(std::isnan(wattsOnly.gpuLoad) && std::isnan(wattsOnly.vram));
    int beforeNodes=nodeCalls;
    auto memory=s.read(false,true,false);
    assert(nodeCalls==beforeNodes && std::isnan(memory.gpuLoad));
    auto sensors=s.read(true,false,false);
    assert(nodeCalls>beforeNodes && std::isfinite(sensors.gpuLoad));
    assert(std::isnan(sensors.vram) && std::isnan(sensors.gpuPower));
    puts("PASS memory-only and power-only samples skip engine queries");
}
