#include <windows.h>
#include <algorithm>
#include <optional>
#include <cassert>
#include <cstdio>

static unsigned probes,starts,logs,failProbe,failStart;
static bool busy,failSend,cancel;
static DWORD lastDelay;
static int frame;
struct MythActive {};
static bool mythRunning(){return busy;}
static void lcdLog(const char*,...){++logs;}
static DWORD waitFake(HANDLE,DWORD ms){
    if(ms) lastDelay=ms;
    return cancel?WAIT_OBJECT_0:WAIT_TIMEOUT;
}
struct Panel {
    void probe(){
        ++probes;
        if(busy) throw MythActive{};
        if(failProbe){--failProbe;throw "offline";}
    }
    void start(){
        ++starts;
        if(failStart){--failStart;throw "device not ready";}
    }
    void send(int,unsigned){if(failSend) throw "short write";}
};
#define WaitForSingleObject waitFake
#include "../src/connection.h"
#undef WaitForSingleObject

int main(){
    bool ready=false;
    Connection c(&ready,true);
    c.connect();
    failSend=true;
    try{c.send(nullptr);assert(false);}catch(const char*){}
    assert(!ready && !logs);
    failSend=false;
    for(int i=0;i<1000;++i) assert(c.send(nullptr));
    assert(ready && !logs && probes==1);
    failSend=true;
    failProbe=15;
    failStart=1;
    assert(!c.send(nullptr));
    assert(lastDelay==30000 && probes==18 && starts==3 && logs<10);
    assert(!c.send(nullptr) && lastDelay==30000);
    failSend=false;
    unsigned before=logs;
    assert(c.send(nullptr) && logs==before+1);
    cancel=true;
    failSend=true;
    try{c.send(nullptr);assert(false);}catch(const StopRequested&){}
    cancel=false;
    busy=true;
    try{c.resumeIfNeeded(nullptr,"offline");assert(false);}catch(const MythActive&){}
    assert(starts==4);
    puts("PASS display recovery");
}
