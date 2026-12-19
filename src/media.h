#pragma once
#include <windows.h>
#include <string>
#include <stdexcept>
#include <vector>
#include <thread>
#include <memory>

struct NativeHandle{
    HANDLE h=nullptr;
    ~NativeHandle(){reset();}
    void reset(HANDLE value=nullptr){if(h && h!=INVALID_HANDLE_VALUE) CloseHandle(h);h=value;}
    operator HANDLE()const{return h;}
    NativeHandle()=default;
    NativeHandle(const NativeHandle&)=delete;
};

// A bounded, one-frame queue. Pipe backpressure paces FFmpeg without a busy loop.
// The job ties the decoder lifetime to the dashboard (or the editor preview).
class Movie {
    NativeHandle job,pipe,process,ready,consume,quit;
    std::vector<BYTE> next;
    std::thread producer;
    bool failed=false;
    void pull(){
        HANDLE events[]={quit,consume};
        while(WaitForMultipleObjects(2,events,FALSE,INFINITE)==WAIT_OBJECT_0+1){
            DWORD done=0;
            while(done<next.size()){
                DWORD n=0;
                if(!ReadFile(pipe,next.data()+done,DWORD(next.size())-done,&n,nullptr) || !n){
                    failed=true; SetEvent(ready);return;
                }
                done+=n;
            }
            SetEvent(ready);
        }
    }
public:
    Movie(const std::wstring& file,int fps,const std::wstring& fit):next(480*480*4){
        wchar_t exe[32768]{};
        std::wstring paths(32768,0);
        DWORD len=GetEnvironmentVariableW(L"PATH",paths.data(),DWORD(paths.size()));
        if(!len || len>=paths.size() || !SearchPathW(paths.c_str(),L"ffmpeg.exe",nullptr,32768,exe,nullptr))
            throw std::runtime_error("FFmpeg not found in PATH");
        std::wstring filter=L"scale=480:480";
        if(fit==L"cover") filter+=L":force_original_aspect_ratio=increase,crop=480:480";
        if(fit==L"contain") filter+=L":force_original_aspect_ratio=decrease,pad=480:480:(ow-iw)/2:(oh-ih)/2";
        std::wstring cmd=L"\""+std::wstring(exe)+L"\" -nostdin -hide_banner -loglevel error -protocol_whitelist file,pipe "
            L"-threads 1 -filter_threads 1 -stream_loop -1 -i \""+file+L"\" -an -sn -dn -vf \"fps="+
            std::to_wstring(fps)+L","+filter+L"\" -pix_fmt bgra -threads 1 -f rawvideo pipe:1";
        job.h=CreateJobObjectW(nullptr,nullptr);
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits{};
        limits.BasicLimitInformation.LimitFlags=JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if(!job.h || !SetInformationJobObject(job,JobObjectExtendedLimitInformation,&limits,sizeof limits))
            throw std::runtime_error("decoder job failed");
        SECURITY_ATTRIBUTES sa{sizeof sa,nullptr,TRUE};
        NativeHandle writer,nul;
        if(!CreatePipe(&pipe.h,&writer.h,&sa,65536) || !SetHandleInformation(pipe,HANDLE_FLAG_INHERIT,0))
            throw std::runtime_error("decoder pipe failed");
        nul.h=CreateFileW(L"NUL",GENERIC_READ|GENERIC_WRITE,FILE_SHARE_READ|FILE_SHARE_WRITE,&sa,OPEN_EXISTING,0,nullptr);
        ready.h=CreateEventW(nullptr,FALSE,FALSE,nullptr);
        consume.h=CreateEventW(nullptr,FALSE,TRUE,nullptr);
        quit.h=CreateEventW(nullptr,TRUE,FALSE,nullptr);
        if(!ready.h || !consume.h || !quit.h || nul.h==INVALID_HANDLE_VALUE) throw std::runtime_error("decoder events");
        STARTUPINFOW si{}; si.cb=sizeof si;si.dwFlags=STARTF_USESTDHANDLES;
        si.hStdOutput=writer;si.hStdInput=nul;si.hStdError=nul;
        PROCESS_INFORMATION pi{};
        if(!CreateProcessW(exe,cmd.data(),nullptr,nullptr,TRUE,CREATE_NO_WINDOW|CREATE_SUSPENDED,
                           nullptr,nullptr,&si,&pi)) throw std::runtime_error("cannot launch FFmpeg");
        process.h=pi.hProcess;
        NativeHandle thread;thread.h=pi.hThread;
        if(!AssignProcessToJobObject(job,process) || ResumeThread(thread)==DWORD(-1)){
            TerminateProcess(process,1); throw std::runtime_error("cannot start decoder job");
        }
        producer=std::thread([this]{pull();});
    }
    void read(void* dst){
        if(WaitForSingleObject(ready,4000)!=WAIT_OBJECT_0 || failed)
            throw std::runtime_error("video decode failed or timed out");
        memcpy(dst,next.data(),next.size());
        SetEvent(consume);
    }
    ~Movie(){
        SetEvent(quit);
        job.reset();
        if(producer.joinable()) producer.join();
    }
};
