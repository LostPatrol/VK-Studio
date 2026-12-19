#include "sample.h"
#include "startup_retry.h"
#include "cpu_sensor.h"
#include "energy.h"
#include <cstdio>
#include <cstdlib>
#include <cstring>

// Same SMN sensor as LibreHardwareMonitor Amd17Cpu, Tctl/Tdie on Granite Ridge.
constexpr int decode(uint32_t raw,int offset=0) {
    if (!raw || raw == UINT32_MAX) return -1;
    int t = int(raw >> 21) * 125;
    if ((raw & 0x80000) || (raw & 0x30000)==0x30000) t -= 49000;
    t -= offset;
    return t > 0 && t <= 115000 ? t : -1;
}
static_assert(decode(401u << 21)==50125);
static_assert(decode((793u << 21)|0x80000)==50125);
static_assert(decode((793u << 21)|0x30000)==50125);
static_assert(decode(UINT32_MAX)==-1 && decode(0)==-1);

using Open = HRESULT(WINAPI*)(HANDLE*);
using Load = HRESULT(WINAPI*)(HANDLE, const UCHAR*, SIZE_T);
using Execute = HRESULT(WINAPI*)(HANDLE, const char*, const ULONG64*, SIZE_T, ULONG64*, SIZE_T, SIZE_T*);
using Close = HRESULT(WINAPI*)(HANDLE);
template<class T> T symbol(HMODULE dll, const char* name) {
    return reinterpret_cast<T>(GetProcAddress(dll, name));
}

static bool stopped(){
    HANDLE stop=OpenEventW(SYNCHRONIZE,FALSE,stopName);
    if(!stop) return false;
    CloseHandle(stop);
    return true;
}
static int runSampler(bool amd,bool continuous,long seconds,bool startup,bool& ready){
    auto dll=LoadLibraryExW(L"C:\\Program Files\\PawnIO\\PawnIOLib.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!dll) { printf("PawnIOLib: %lu\n",GetLastError()); return 4; }
    struct Library { HMODULE dll; ~Library(){FreeLibrary(dll);} } library{dll};
    auto open=symbol<Open>(dll,"pawnio_open");
    auto load=symbol<Load>(dll,"pawnio_load");
    auto execute=symbol<Execute>(dll,"pawnio_execute");
    auto close=symbol<Close>(dll,"pawnio_close");
    if (!open || !load || !execute || !close) return 4;
    HANDLE driver=nullptr;
    HRESULT hr=open(&driver);
    if (FAILED(hr)) {printf("pawnio_open %08lX (run elevated)\n",hr); return 5;}
    auto res=FindResourceW(nullptr,MAKEINTRESOURCEW(amd?101:102),MAKEINTRESOURCEW(10));
    auto data=static_cast<const UCHAR*>(LockResource(LoadResource(nullptr,res)));
    if (!data || FAILED(hr=load(driver,data,SizeofResource(nullptr,res)))) {
        printf("module load %08lX\n",hr); close(driver); return 6;
    }
    HANDLE pci=nullptr;
    int calibration=0;
    if(amd){
        calibration=amdOffset(CpuBrand{}.name);
        pci=CreateMutexExW(nullptr,L"Global\\Access_PCI",0,SYNCHRONIZE|MUTEX_MODIFY_STATE);
        if(!pci) {printf("Access_PCI %lu\n",GetLastError()); close(driver); return 7;}
    }else{
        ULONG64 address=0x1a2, raw=0;
        SIZE_T count=0;
        hr=execute(driver,"ioctl_read_msr",&address,1,&raw,1,&count);
        calibration=int((raw>>16)&255);
        if(FAILED(hr) || count!=1 || calibration<60 || calibration>125){
            puts("Invalid Intel temperature target"); close(driver); return 7;
        }
    }
    auto msr=[&](ULONG64 address,ULONG64& value){
        SIZE_T count=0;
        return SUCCEEDED(execute(driver,"ioctl_read_msr",&address,1,&value,1,&count)) && count==1;
    };
    PackageEnergy energy;
    ULONG64 units=0;
    const ULONG64 counter=amd?0xc001029b:0x611;
    bool atom=false;
    if(!amd){
        int id[4];__cpuid(id,1);
        unsigned model=((id[0]>>12)&0xf0)|((id[0]>>4)&15);
        atom=model==0x37 || model==0x4c || model==0x4d || model==0x5a || model==0x5d;
    }
    bool powerAvailable=msr(amd?0xc0010299:0x606,units) && energy.init(units,atom);
    HANDLE map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,16,sampleName);
    if (!map || GetLastError()==ERROR_ALREADY_EXISTS) {
        puts("Mapping unavailable or sampler already running");
        if(map) CloseHandle(map);
        if(pci) CloseHandle(pci);
        close(driver);
        return 8;
    }
    auto out=static_cast<volatile LONG64*>(MapViewOfFile(map,FILE_MAP_WRITE,0,0,16));
    if (!out) {CloseHandle(map); if(pci) CloseHandle(pci); close(driver); return 9;}
    // Instantiate separate loops so the steady state has no vendor dispatch.
    auto sample=[&]<bool isAmd>(){
        auto start=GetTickCount64();
        int errors=0;
        for(unsigned long long i=0;continuous || i<static_cast<unsigned long long>(seconds);++i) {
            if(stopped()) break;
            ULONG64 address=isAmd?0x59800:0x1b1, raw=0;
            SIZE_T count=0;
            int t=-1;
            DWORD wait=isAmd?WaitForSingleObject(pci,100):WAIT_OBJECT_0;
            if(wait==WAIT_OBJECT_0 || wait==WAIT_ABANDONED) {
                hr=execute(driver,isAmd?"ioctl_read_smn":"ioctl_read_msr",&address,1,&raw,1,&count);
                if constexpr(isAmd) ReleaseMutex(pci);
                if(SUCCEEDED(hr) && count==1) t=isAmd?decode(uint32_t(raw),calibration):intelTemperature(uint32_t(raw),calibration);
            }
            if(t<0) {
                if(i==0 && startup) return 1;
                ++errors;
                printf("unavailable: wait=%lu hr=%08lX count=%zu\n",wait,hr,count);
            }else if(i==0 || i%30==0){
                if(i==0) ready=true;
                printf("%s %.3f C\n",isAmd?"Tdie":"Package",t*0.001);
            }
            int mw=-1;
            if(powerAvailable){
                ULONG64 value=0;
                if(msr(counter,value)){
                    ULONGLONG tick;
                    QueryInterruptTimePrecise(&tick);
                    mw=energy.milliwatts(uint32_t(value),tick);
                }else{
                    if(!i)powerAvailable=false;
                    energy.reset();
                }
            }
            auto stamp=GetTickCount();
            InterlockedExchange64(out+1,packSample(stamp,mw));
            InterlockedExchange64(out,packSample(stamp,t));
            auto next=start+(i+1)*1000ULL, now=GetTickCount64();
            if(next>now) Sleep(DWORD(next-now));
            else start=now-(i+1)*1000ULL;
        }
        return errors;
    };
    int errors=amd?sample.operator()<true>():sample.operator()<false>();
    InterlockedExchange64(out+1,0);
    InterlockedExchange64(out,0);
    UnmapViewOfFile((const void*)out);
    CloseHandle(map); if(pci) CloseHandle(pci); close(driver);
    return errors ? 10 : 0;
}

int main(int argc, char** argv) {
    if (argc==2 && !strcmp(argv[1],"stop")) {
        HANDLE e=CreateEventW(nullptr,TRUE,TRUE,stopName);
        if (!e || GetLastError()==ERROR_ALREADY_EXISTS) return 1;
        Sleep(1600);
        CloseHandle(e);
        return 0;
    }
    char* tail=nullptr;
    bool startup=argc==2 && !strcmp(argv[1],"startup");
    bool continuous=startup || (argc==2 && !strcmp(argv[1],"run"));
    long seconds=argc==2 ? strtol(argv[1],&tail,10) : 0;
    if(!continuous && (seconds<1 || seconds>7200 || !tail || *tail)) {
        puts("vk-cpu <seconds: 1..7200> | run | startup | stop"); return 2;
    }
    auto sensor=cpuSensor();
    if(sensor==Sensor::none){ puts("Unsupported CPU sensor"); return 3; }
    SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32);
    bool amd=sensor==Sensor::amd;
    bool ready=false;
    if(!startup) return runSampler(amd,continuous,seconds,false,ready);
    return retryStartup([&](bool& active){
        return stopped()?0:runSampler(amd,true,0,true,active);
    },[](uint64_t ms){
        // The existing stop signal is held for 1.6 s. Observe it during backoff.
        auto until=GetTickCount64()+ms;
        for(;;){
            if(stopped()) return true;
            auto now=GetTickCount64();
            if(now>=until) return false;
            Sleep(DWORD(until-now>500?500:until-now));
        }
    },GetTickCount64);
}



