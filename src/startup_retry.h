#pragma once
#include <cstdint>

// Only used by logon tasks. A running session owns the thread until it exits.
// Once it accepts its first sample/frame, later exits are never retried.
template<class Attempt,class Wait,class Clock>
int retryStartup(Attempt attempt,Wait wait,Clock now){
    constexpr uint64_t interval=3000, limit=120000;
    const auto start=now();
    int result=1;
    while(now()-start<limit){
        bool ready=false;
        result=attempt(ready);
        if(ready || result==0) return result;
        const auto elapsed=now()-start;
        if(elapsed>=limit-interval) break;
        if(wait(interval)) return 0;
    }
    return result;
}
