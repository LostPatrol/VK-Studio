#include "../src/startup_retry.h"
#include <cassert>
#include <cstdio>

int main(){
    uint64_t tick=0;
    int count=0;
    auto now=[&]{return tick;};
    auto wait=[&](uint64_t ms){assert(ms==3000); tick+=ms; return false;};
    int result=retryStartup([&](bool& ready){
        assert(!ready && tick==count*3000ULL);
        ++count;
        return 5;
    },wait,now);
    assert(result==5 && tick==117000 && count==40);

    count=0; tick=0;
    result=retryStartup([&](bool& ready){
        ++count;
        if(count==3){
            ready=true;
            return 7; // A later runtime failure must not restart the session.
        }
        return 5;
    },wait,now);
    assert(result==7 && count==3 && tick==6000);

    tick=0;
    result=retryStartup([](bool&){return 1;},[](uint64_t){return true;},now);
    assert(result==0 && tick==0);
    result=retryStartup([](bool&){return 0;},wait,now);
    assert(result==0 && tick==0);

    count=0;
    result=retryStartup([&](bool&){
        assert(tick<120000);
        ++count;
        tick+=1000;
        return 4;
    },wait,now);
    assert(count==30 && tick==117000 && result==4);

    tick=0;count=0;
    result=retryStartup([&](bool&){++count;return 1;},
        [&](uint64_t){tick=120000;return false;},now);
    assert(count==1 && result==1);
    puts("PASS immediate, 3s, 120s deadline, stop, ready, slow attempts, oversleep");
}
