#pragma once
struct StopRequested {};
// The two Windows clocks differ by suspend time. No hidden window or
// polling thread is needed on this S3 system.
static ULONGLONG suspendedMs(){
    ULONGLONG active=0;
    QueryUnbiasedInterruptTime(&active);
    auto ticks=GetTickCount64();
    return ticks>active/10000 ? ticks-active/10000 : 0;
}

class Connection {
    std::optional<Panel> panel;
    ULONGLONG slept=suspendedMs();
    unsigned sent=0;
    ULONGLONG lastRecovery=0;
    bool* startupReady;
    bool continuous;
public:
    explicit Connection(bool* ready=nullptr,bool keep=false):startupReady(ready),continuous(keep){}
    void connect(){
        panel.emplace();
        panel->probe();
        panel->start();
        sent=0;
    }
    bool resumeIfNeeded(HANDLE stop,const char* failure=nullptr) {
        auto now=suspendedMs();
        if(now<=slept+250 && !failure) return false;
        const bool repeated=failure && lastRecovery && GetTickCount64()-lastRecovery<30000;
        panel.reset();
        if(repeated && !continuous) throw "repeated USB failure after reconnect";
        lcdLog("reconnect cause=%s sleep_ms=%llu frames=%u",failure?failure:"resume",
               now>slept?now-slept:0,sent);
        DWORD delay=repeated?30000:1000;
        for(unsigned attempt=1;;++attempt){
            DWORD state=WaitForSingleObject(stop,delay);
            if(state==WAIT_OBJECT_0) throw StopRequested{};
            if(state!=WAIT_TIMEOUT) throw "stop wait failed";
            try {
                // Always release a failed session and identify the hardware again.
                // Never continue a partial command sequence or reset the USB bus.
                panel.emplace();
                panel->probe();
                if(WaitForSingleObject(stop,0)==WAIT_OBJECT_0) throw StopRequested{};
                if(mythRunning()) throw MythActive{};
                panel->start();
            } catch(const char* error){
                panel.reset();
                if(attempt==1 || (attempt&(attempt-1))==0)
                    lcdLog("retry=%u error=%s",attempt,error);
                if(!continuous && attempt>=12) throw;
                if(continuous) delay=std::min<DWORD>(delay*2,30000);
                continue;
            }
            sent=0;
            slept=suspendedMs();
            lastRecovery=GetTickCount64();
            return true;
        }
    }
    bool send(HANDLE stop){
        try {
            if(sent%10==0 && mythRunning()) throw MythActive{};
            panel->send(frame,sent);
        } catch(const char* error){
            if(startupReady && !*startupReady) throw;
            resumeIfNeeded(stop,error);
            return false;
        }
        ++sent;
        if(sent==1){
            if(startupReady) *startupReady=true;
            if(lastRecovery) lcdLog("recovered first frame sent");
            puts("First frame accepted");
        }
        return true;
    }
};
