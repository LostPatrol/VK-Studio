#pragma once
#include <windows.h>
#include <cstdio>
#include <cstdarg>

// Fault path only. No open log handle, periodic flush, or dependency on Studio.
__declspec(noinline) static void lcdLog(const char* format,...) noexcept {
    wchar_t dir[MAX_PATH],path[MAX_PATH],old[MAX_PATH];
    DWORD n=GetEnvironmentVariableW(L"LOCALAPPDATA",dir,MAX_PATH);
    if(!n || n>=MAX_PATH-32) return;
    wcscat_s(dir,L"\\VK Studio");
    CreateDirectoryW(dir,nullptr);
    swprintf_s(path,L"%ls\\vk-lcd.log",dir);
    WIN32_FILE_ATTRIBUTE_DATA attr{};
    if(GetFileAttributesExW(path,GetFileExInfoStandard,&attr) &&
       (attr.nFileSizeHigh || attr.nFileSizeLow>=256*1024)){
        swprintf_s(old,L"%ls.1",path);
        if(!MoveFileExW(path,old,MOVEFILE_REPLACE_EXISTING)) return;
    }
    HANDLE file=CreateFileW(path,FILE_APPEND_DATA,FILE_SHARE_READ|FILE_SHARE_WRITE,
                            nullptr,OPEN_ALWAYS,FILE_ATTRIBUTE_NORMAL,nullptr);
    if(file==INVALID_HANDLE_VALUE) return;
    SYSTEMTIME t;
    GetLocalTime(&t);
    char line[1024];
    int prefix=sprintf_s(line,"%04u-%02u-%02u %02u:%02u:%02u.%03u pid=%lu ",
        t.wYear,t.wMonth,t.wDay,t.wHour,t.wMinute,t.wSecond,t.wMilliseconds,GetCurrentProcessId());
    va_list args;
    va_start(args,format);
    _vsnprintf_s(line+prefix,sizeof(line)-prefix-2,_TRUNCATE,format,args);
    va_end(args);
    strcat_s(line,"\n");
    DWORD written;
    WriteFile(file,line,DWORD(strlen(line)),&written,nullptr);
    CloseHandle(file);
}

static void lcdWideError(const char* stage,const wchar_t* error){
    char detail[2048]{};
    WideCharToMultiByte(CP_UTF8,0,error,-1,detail,sizeof detail,nullptr,nullptr);
    lcdLog("%s: %s",stage,detail);
}

static LONG WINAPI lcdCrash(EXCEPTION_POINTERS* info){
    auto e=info->ExceptionRecord;
    if(e->ExceptionCode!=EXCEPTION_STACK_OVERFLOW)
        lcdLog("unhandled exception=0x%08lX address=%p",e->ExceptionCode,e->ExceptionAddress);
    return EXCEPTION_CONTINUE_SEARCH;
}
