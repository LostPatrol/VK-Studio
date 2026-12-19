#pragma once
#include <windows.h>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <memory>
#include <vector>

// Windows x64 ABI for the read-only driver entry points used below.
// Resolve by PCI address once, never assume that device zero is the chosen GPU.
class GpuPower {
    HMODULE library=nullptr;
    template<class T> T api(const char* name){
        return reinterpret_cast<T>(GetProcAddress(library,name));
    }
    using Address=D3DKMT_ADAPTERADDRESS;
    using Read=double(GpuPower::*)(double&);
    Read sample=nullptr;
    void* device=nullptr;
    static double valid(double w){return w>0 && w<=3000?w:NAN;}

    // AMD ADL2. Prefer total board power. ASIC power is only meaningful here
    // for a discrete GPU (an APU may include CPU package power).
    struct Adapter {
        int size,index;
        char udid[256];
        int bus,slot,function,vendor;
        char name[256],display[256];
        int present,exists;
        char paths[768];
        int osIndex;
    };
    struct Log {int size;struct {int supported,value;} sensor[256];};
    static_assert(sizeof(Adapter)==1572 && sizeof(Log)==2052);
    static void* allocate(int bytes){return std::malloc(size_t(bytes));}
    int (*destroy)(void*)=nullptr;
    int (*query)(void*,int,Log*)=nullptr;
    int adapter=-1,channel=0;
    bool amd(const Address& address,bool discrete){
        library=LoadLibraryExW(L"atiadlxx.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
        if(!library)return false;
        auto create=api<int(*)(void*(*)(int),int,void**)>("ADL2_Main_Control_Create");
        destroy=api<decltype(destroy)>("ADL2_Main_Control_Destroy");
        auto count=api<int(*)(void*,int*)>("ADL2_Adapter_NumberOfAdapters_Get");
        auto info=api<int(*)(void*,Adapter*,int)>("ADL2_Adapter_AdapterInfo_Get");
        query=api<decltype(query)>("ADL2_New_QueryPMLogData_Get");
        if(!create||!destroy||!count||!info||!query||create(allocate,0,&device)!=0)return false;
        int n=0;
        if(count(device,&n)!=0||n<=0||n>256)return false;
        std::vector<Adapter> list(n);
        if(info(device,list.data(),n*int(sizeof(Adapter)))!=0)return false;
        for(auto& a:list){
            if(a.bus!=int(address.BusNumber)||a.slot!=int(address.DeviceNumber)||
               a.function!=int(address.FunctionNumber)||a.vendor!=1002)continue;
            Log data{}; data.size=sizeof data;
            if(query(device,a.index,&data)!=0)continue;
            if(data.sensor[73].supported)channel=73;
            else if(discrete && data.sensor[23].supported)channel=23;
            else return false;
            adapter=a.index;
            sample=&GpuPower::readAmd;
            return true;
        }
        return false;
    }
    double readAmd(double& temp){
        Log data{};data.size=sizeof data;
        if(query(device,adapter,&data)!=0)return NAN;
        auto edge=data.sensor[8];
        if(edge.supported && edge.value>0 && edge.value<150)temp=edge.value;
        auto power=data.sensor[channel];
        return power.supported?valid(power.value):NAN;
    }

    // NVIDIA NVML reports milliwatts.
    int (*shutdown)()=nullptr;
    int (*usage)(void*,unsigned*)=nullptr;
    bool nvidia(const Address& a){
        library=LoadLibraryExW(L"nvml.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
        if(!library)return false;
        auto init=api<int(*)()>("nvmlInit_v2");
        auto done=api<int(*)()>("nvmlShutdown");
        auto find=api<int(*)(const char*,void**)>("nvmlDeviceGetHandleByPciBusId_v2");
        usage=api<decltype(usage)>("nvmlDeviceGetPowerUsage");
        if(!init||!done||!find||!usage||init()!=0)return false;
        shutdown=done;
        char bus[32];
        sprintf_s(bus,"0000:%02X:%02X.%X",a.BusNumber,a.DeviceNumber,a.FunctionNumber);
        if(find(bus,&device)!=0)return false;
        sample=&GpuPower::readNvidia;
        return true;
    }
    double readNvidia(double&){
        unsigned mw=0;
        return usage(device,&mw)==0?valid(mw*.001):NAN;
    }

    // Intel Level Zero Sysman card domain, microjoules and microseconds.
    struct Pci {
        uint32_t type;void* next;
        uint32_t domain,bus,slot,function;
        int32_t generation,width;int64_t bandwidth;
        uint8_t flags[3];
    };
    static_assert(sizeof(Pci)==56);
    struct Counter {uint64_t energy,time;} previous{};
    int (*counter)(void*,Counter*)=nullptr;
    bool intel(const Address& a){
        library=LoadLibraryExW(L"ze_loader.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
        if(!library)return false;
        auto init=api<int(*)(uint32_t)>("zesInit");
        auto drivers=api<int(*)(uint32_t*,void**)>("zesDriverGet");
        auto devices=api<int(*)(void*,uint32_t*,void**)>("zesDeviceGet");
        auto properties=api<int(*)(void*,Pci*)>("zesDevicePciGetProperties");
        auto domain=api<int(*)(void*,void**)>("zesDeviceGetCardPowerDomain");
        counter=api<decltype(counter)>("zesPowerGetEnergyCounter");
        if(!init||!drivers||!devices||!properties||!domain||!counter||init(0)!=0)return false;
        void* driver[16]{};uint32_t n=16;
        if(drivers(&n,driver)!=0||n>16)return false;
        for(uint32_t i=0;i<n;i++){
            void* gpu[32]{};uint32_t count=32;
            if(devices(driver[i],&count,gpu)!=0||count>32)continue;
            for(uint32_t j=0;j<count;j++){
                Pci p{};p.type=2;
                if(properties(gpu[j],&p)!=0 || p.domain || p.bus!=a.BusNumber ||
                   p.slot!=a.DeviceNumber || p.function!=a.FunctionNumber)continue;
                if(domain(gpu[j],&device)!=0)return false;
                sample=&GpuPower::readIntel;
                return true;
            }
        }
        return false;
    }
    double readIntel(double&){
        Counter next{};
        if(counter(device,&next)!=0){previous={};return NAN;}
        auto old=previous;previous=next;
        if(!old.time || next.time<=old.time || next.time-old.time>4000000 || next.energy<old.energy)return NAN;
        return valid(double(next.energy-old.energy)/double(next.time-old.time));
    }
public:
    ~GpuPower(){
        if(destroy && device)destroy(device);
        if(shutdown)shutdown();
        if(library)FreeLibrary(library);
    }
    static std::unique_ptr<GpuPower> open(D3DKMT_HANDLE handle){
        D3DKMT_QUERY_DEVICE_IDS ids{};
        Address address{};
        D3DKMT_QUERYADAPTERINFO id{handle,KMTQAITYPE_PHYSICALADAPTERDEVICEIDS,&ids,sizeof ids};
        D3DKMT_QUERYADAPTERINFO pci{handle,KMTQAITYPE_ADAPTERADDRESS,&address,sizeof address};
        if(D3DKMTQueryAdapterInfo(&id)<0||D3DKMTQueryAdapterInfo(&pci)<0)return {};
        auto power=std::make_unique<GpuPower>();
        switch(ids.DeviceIds.VendorID){
        case 0x1002:{
            D3DKMT_SEGMENTGROUPSIZEINFO groups{};
            D3DKMT_QUERYADAPTERINFO q{handle,KMTQAITYPE_GETSEGMENTGROUPSIZE,&groups,sizeof groups};
            bool discrete=D3DKMTQueryAdapterInfo(&q)>=0 && groups.NonLocalMemory>0;
            if(power->amd(address,discrete))return power;
            break;
        }
        case 0x10de:if(power->nvidia(address))return power;break;
        case 0x8086:if(power->intel(address))return power;break;
        }
        return {};
    }
    double read(double& temp){return (this->*sample)(temp);}
};
