#pragma once
#include "sample.h"
#include <winternl.h>
#include <d3dkmthk.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <string>
#include "gpu_power.h"

struct Metrics {
    double cpuTemp=NAN, cpuLoad=NAN, gpuTemp=NAN, gpuLoad=NAN;
    double cpuPower=NAN, gpuPower=NAN;
    double ram=NAN, used=NAN, total=NAN;
    SYSTEMTIME time{};
    double vram=NAN, vramUsed=NAN, vramTotal=NAN;
};

// Rank once at discovery. Keep the first adapter on ties.
struct GpuRank {
    int tier;
    uint64_t bytes;
    constexpr bool better(GpuRank other)const{
        return tier!=other.tier?tier>other.tier:bytes>other.bytes;
    }
};
// WDDM RunningTime can be negative even while an engine is busy.
// Only two successful, adjacent samples can establish a usable delta.
struct EngineCounter {
    LONGLONG previous=0;
    bool ready=false;

    double update(LONGLONG value,ULONGLONG elapsed){
        const auto before=previous;
        const bool paired=ready;
        previous=value;
        ready=true;
        if(!paired || !elapsed || elapsed>=40000000 || value<before) return -1;
        // Subtract unsigned to avoid signed overflow across zero. Both clocks
        // use 100 ns ticks. Allow 10 ms of skew between sequential node reads.
        const auto busy=uint64_t(value)-uint64_t(before);
        if(busy>elapsed+100000) return -1;
        return 100.*busy/elapsed;
    }
};

class Gpu {
    D3DKMT_HANDLE handle=0;
    LUID luid{};
    std::unique_ptr<GpuPower> power;
    bool powerChecked=false;
    ULONG nodes=0, segmentCount=0;
    uint64_t dedicatedMask=0, capacity=0;
    void readMemory(Metrics& m){
        if(!segmentCount)return;
        m.vramTotal=capacity/1073741824.;
        // Discover non-aperture segments once per adapter. Never include shared RAM.
        uint64_t mask=0, used=0;
        for(ULONG i=0;i<segmentCount;i++){
            uint64_t bit=uint64_t(1)<<i;
            if(dedicatedMask && !(bit&dedicatedMask))continue;
            D3DKMT_QUERYSTATISTICS q{};
            q.AdapterLuid=luid;q.Type=D3DKMT_QUERYSTATISTICS_SEGMENT;q.QuerySegment.SegmentId=i;
            if(D3DKMTQueryStatistics(&q)<0){
                // A driver may expose engine counters without segment statistics.
                D3DKMT_QUERYSTATISTICS adapter{};
                adapter.Type=D3DKMT_QUERYSTATISTICS_ADAPTER;
                adapter.AdapterLuid=luid;
                if(D3DKMTQueryStatistics(&adapter)<0){close();retry=GetTickCount64()+5000;}
                else segmentCount=0;
                return;
            }
            auto& seg=q.QueryResult.SegmentInformation;
            if(!seg.Aperture){mask|=bit;used+=seg.BytesResident;}
        }
        dedicatedMask=mask;
        if(!mask){segmentCount=0;return;}
        if(used>capacity)return;
        m.vramUsed=used/1073741824.;
        m.vram=100.*used/capacity;
    }
    std::array<EngineCounter,64> running{};
    ULONGLONG last=0, retry=0;
    void close(){
        power.reset();powerChecked=false;
        if(handle){D3DKMT_CLOSEADAPTER c{handle}; D3DKMTCloseAdapter(&c);}
        capacity=dedicatedMask=0;segmentCount=0;
        handle=0; last=0; running.fill({});
    }
    void open(){
        D3DKMT_ADAPTERINFO entries[32]{};
        D3DKMT_ENUMADAPTERS2 list{32,entries};
        if(D3DKMTEnumAdapters2(&list)<0) return;
        GpuRank best{};
        for(ULONG i=0;i<list.NumAdapters;i++){
            auto a=entries[i];
            D3DKMT_ADAPTERTYPE type{};
            D3DKMT_QUERYADAPTERINFO typ{a.hAdapter,KMTQAITYPE_ADAPTERTYPE,&type,sizeof type};
            if(D3DKMTQueryAdapterInfo(&typ)>=0 && type.RenderSupported &&
               !type.IndirectDisplayDevice && !type.SoftwareDevice && !type.Paravirtualized){
                D3DKMT_SEGMENTSIZEINFO sizes{};
                D3DKMT_QUERYADAPTERINFO info{a.hAdapter,KMTQAITYPE_GETSEGMENTSIZE,&sizes,sizeof sizes};
                if(D3DKMTQueryAdapterInfo(&info)<0) sizes={};
                GpuRank rank{type.HybridDiscrete?3:type.HybridIntegrated?1:2,sizes.DedicatedVideoMemorySize};
                D3DKMT_QUERYSTATISTICS q{};
                q.AdapterLuid=a.AdapterLuid;
                q.Type=D3DKMT_QUERYSTATISTICS_ADAPTER;
                if(rank.better(best) && D3DKMTQueryStatistics(&q)>=0 && q.QueryResult.AdapterInformation.NodeCount){
                    close();
                    best=rank;
                    capacity=rank.bytes;
                    segmentCount=q.QueryResult.AdapterInformation.NbSegments;
                    if(!capacity || segmentCount>64) segmentCount=0;
                    nodes=std::min<ULONG>(q.QueryResult.AdapterInformation.NodeCount,ULONG(running.size()));
                    handle=a.hAdapter; luid=a.AdapterLuid;
                    continue;
                }
            }
            D3DKMT_CLOSEADAPTER c{a.hAdapter}; D3DKMTCloseAdapter(&c);
        }
        if(!handle) retry=ULLONG_MAX;
    }
    void ensureOpen(){
        if(handle || GetTickCount64()<retry) return;
        retry=GetTickCount64()+5000;
        open();
    }
public:
    ~Gpu(){close();}
    std::wstring name(){
        ensureOpen();
        D3DKMT_ADAPTERREGISTRYINFO registry{};
        D3DKMT_QUERYADAPTERINFO info{handle,KMTQAITYPE_ADAPTERREGISTRYINFO,&registry,sizeof registry};
        if(!handle || D3DKMTQueryAdapterInfo(&info)<0 || !registry.AdapterString[0]) return L"--";
        registry.AdapterString[MAX_PATH-1]=0;
        return registry.AdapterString;
    }
    ULONG adapter()const{return luid.LowPart;}
    void read(Metrics& m,bool withMemory,bool withEngines,bool withPower){
        ensureOpen();
        if(!handle) return;
        if(withMemory)readMemory(m);
        if(!handle)return;
        if(withPower){
            if(!powerChecked){power=GpuPower::open(handle);powerChecked=true;}
            if(power)m.gpuPower=power->read(m.gpuTemp);
        }
        if(!withEngines)return;
        if(!std::isfinite(m.gpuTemp)){
            D3DKMT_ADAPTER_PERFDATA data{};
            D3DKMT_QUERYADAPTERINFO info{handle,KMTQAITYPE_ADAPTERPERFDATA,&data,sizeof data};
            if(D3DKMTQueryAdapterInfo(&info)>=0 && data.Temperature>0 && data.Temperature<1500)
                m.gpuTemp=data.Temperature/10.;
        }
        ULONGLONG tick=0;
        QueryInterruptTimePrecise(&tick);
        const auto elapsed=last && tick>last?tick-last:0;
        double peak=-1;
        bool valid=false;
        for(ULONG n=0;n<nodes;n++){
            D3DKMT_QUERYSTATISTICS q{};
            q.AdapterLuid=luid; q.Type=D3DKMT_QUERYSTATISTICS_NODE; q.QueryNode.NodeId=n;
            if(D3DKMTQueryStatistics(&q)<0){running[n]={};continue;}
            auto value=q.QueryResult.NodeInformation.GlobalInformation.RunningTime.QuadPart;
            peak=std::max(peak,running[n].update(value,elapsed));
            valid=true;
        }
        last=tick;
        if(peak>=0) m.gpuLoad=std::min(100.,peak);
        if(!valid && !std::isfinite(m.gpuTemp)) close();
    }
};

class Sampler {
    Reader reader;
    Gpu gpu;
    uint64_t idle=0,total=0;
    static uint64_t ticks(FILETIME f){return (uint64_t(f.dwHighDateTime)<<32)|f.dwLowDateTime;}
public:
    std::wstring gpuName(){return gpu.name();}
    ULONG adapter()const{return gpu.adapter();}
    Metrics read(bool withGpu=true,bool withMemory=false,bool withPower=false){
        Metrics m;
        GetLocalTime(&m.time);
        int mw=-1;
        int raw=reader.read(&mw);
        if(mw>0)m.cpuPower=mw/1000.;
        if(raw>0) m.cpuTemp=raw/1000.;
        FILETIME fi{},fk{},fu{};
        if(GetSystemTimes(&fi,&fk,&fu)){
            auto a=ticks(fi),b=ticks(fk)+ticks(fu);
            if(total && b>total && a>=idle) m.cpuLoad=std::clamp(100.-100.*(a-idle)/(b-total),0.,100.);
            idle=a;total=b;
        }
        MEMORYSTATUSEX mem{};mem.dwLength=sizeof mem;
        if(GlobalMemoryStatusEx(&mem) && mem.ullTotalPhys){
            m.total=mem.ullTotalPhys/1073741824.;
            m.used=m.total-mem.ullAvailPhys/1073741824.;
            m.ram=m.used*100/m.total;
        }
        if(withGpu||withMemory||withPower) gpu.read(m,withMemory,withGpu,withPower);
        return m;
    }
};




