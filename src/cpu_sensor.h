#pragma once
#include <intrin.h>
#include <cstdint>
#include <cstring>

enum class Sensor { none, amd, intel };
constexpr Sensor selectSensor(bool amd,bool intel,unsigned signature,unsigned thermal){
    unsigned family=(signature>>8)&15;
    if(family==15) family+=(signature>>20)&255;
    if(amd && (family==0x17 || family==0x19 || family==0x1a)) return Sensor::amd;
    // CPUID.06H:EAX[6] advertises package thermal management.
    if(intel && (thermal & (1u<<6))) return Sensor::intel;
    return Sensor::none;
}
inline Sensor cpuSensor(){
    int id[4]; __cpuid(id,0);
    int maxLeaf=id[0];
    if(maxLeaf<1) return Sensor::none;
    bool amd=id[1]==0x68747541 && id[3]==0x69746e65 && id[2]==0x444d4163;
    bool intel=id[1]==0x756e6547 && id[3]==0x49656e69 && id[2]==0x6c65746e;
    __cpuid(id,1);
    unsigned signature=id[0];
    if(maxLeaf>=6) __cpuid(id,6);
    return selectSensor(amd,intel,signature,maxLeaf>=6?unsigned(id[0]):0);
}
struct CpuBrand {
    char name[49]{};
    CpuBrand(){
        int id[4]; __cpuid(id,0x80000000);
        if(unsigned(id[0])<0x80000004u) return;
        for(int i=0;i<3;i++){
            __cpuid(id,0x80000002+i);
            memcpy(name+16*i,id,16);
        }
    }
};
inline int amdOffset(const char* brand){
    if(strstr(brand,"Threadripper 19") || strstr(brand,"Threadripper 29")) return 27000;
    if(strstr(brand," 1600X") || strstr(brand," 1700X") || strstr(brand," 1800X")) return 20000;
    if(strstr(brand," 2700X")) return 10000;
    return 0;
}
constexpr int intelTemperature(uint32_t raw,int target){
    if(!(raw&0x80000000u) || raw==UINT32_MAX) return -1;
    int t=target-int((raw>>16)&127);
    return t>0 && t<=115 ? t*1000 : -1;
}
