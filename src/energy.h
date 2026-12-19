#pragma once
#include <cstdint>
#include <cmath>

// AMD package energy and Intel RAPL use 32-bit wrapping counters.
// The first sample, discontinuities and failed reads never become zero watts.
class PackageEnergy {
    uint32_t last=0;
    uint64_t stamp=0;
    double joules=0;
public:
    bool init(uint64_t units,bool atom=false){
        unsigned exponent=(units>>8)&31;
        if(!exponent || exponent>24 || units==UINT64_MAX)return false;
        joules=atom?(1u<<exponent)*1e-6:1./(1u<<exponent);
        return true;
    }
    void reset(){stamp=0;}
    int milliwatts(uint32_t count,uint64_t now){
        uint32_t delta=count-last;
        auto elapsed=now-stamp;
        bool valid=stamp && elapsed>=1000000 && elapsed<=40000000 && delta;
        last=count;stamp=now;
        if(!valid)return -1;
        double watts=delta*joules*1e7/elapsed; // interrupt time in 100 ns ticks
        return watts>0 && watts<=3000?int(watts*1000+.5):-1;
    }
};
