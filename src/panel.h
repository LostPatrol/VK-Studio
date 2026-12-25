#pragma once
#include <windows.h>
#include <setupapi.h>
#include <hidsdi.h>
#include <tlhelp32.h>
#include <array>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <lusb0_usb.h>
#include "lcd_log.h"

// Adapted from hogancv/valkyrie-240-lcd and itsmylife44/LcdFusion (MIT).
// MCVKA05 only. USB ID is shared by incompatible panels.
using Report = std::array<unsigned char,8>;
using Frame = std::array<unsigned char,480*480*2+16>;
constexpr Report header{0xff,0,0,0,0,0x1e,1,0xe0};
constexpr Report trailer{0xff,0xc0};
static_assert(sizeof(Frame)==460816);

struct MythActive {};
inline bool mythRunning() {
    auto snap=CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS,0);
    if (snap==INVALID_HANDLE_VALUE) throw "process snapshot failed";
    PROCESSENTRY32W p{};
    p.dwSize=sizeof p;
    bool busy=false;
    if (Process32FirstW(snap,&p)) {
        do {
            busy=!_wcsicmp(p.szExeFile,L"MythCool.exe") || !_wcsicmp(p.szExeFile,L"MythCoolLite.exe");
        } while(!busy && Process32NextW(snap,&p));
    }
    DWORD status=GetLastError();
    CloseHandle(snap);
    if(!busy && status!=ERROR_NO_MORE_FILES) throw "process enumeration failed";
    return busy;
}

class Panel {
    HANDLE hid=INVALID_HANDLE_VALUE;
    usb_dev_handle* dev=nullptr;
    HMODULE dll=nullptr;
    bool claimed=false;
    decltype(&usb_close) closeDevice=nullptr;
    decltype(&usb_release_interface) release=nullptr;
    decltype(&usb_bulk_write) write=nullptr;
    template<class T> T api(const char* name) {
        FARPROC p=GetProcAddress(dll,name);
        if(!p) throw "libusb0 export missing";
        return reinterpret_cast<T>(p);
    }
    void openHid() {
        GUID guid; HidD_GetHidGuid(&guid);
        auto list=SetupDiGetClassDevsW(&guid,nullptr,nullptr,DIGCF_DEVICEINTERFACE|DIGCF_PRESENT);
        if(list==INVALID_HANDLE_VALUE) throw "HID list";
        SP_DEVICE_INTERFACE_DATA item{};
        item.cbSize=sizeof item;
        unsigned matches=0;
        for(DWORD i=0;SetupDiEnumDeviceInterfaces(list,nullptr,&guid,i,&item);i++) {
            alignas(8) BYTE buf[4096]{};
            auto path=reinterpret_cast<SP_DEVICE_INTERFACE_DETAIL_DATA_W*>(buf);
            path->cbSize=sizeof *path;
            if(!SetupDiGetDeviceInterfaceDetailW(list,&item,path,sizeof buf,nullptr,nullptr)) continue;
            auto s=path->DevicePath;
            CharLowerBuffW(s,DWORD(wcslen(s)));
            if(!wcsstr(s,L"vid_345f&pid_9132&mi_00")) continue;
            if(++matches==1)
                hid=CreateFileW(s,GENERIC_READ|GENERIC_WRITE,FILE_SHARE_READ|FILE_SHARE_WRITE,
                                nullptr,OPEN_EXISTING,0,nullptr);
        }
        SetupDiDestroyDeviceInfoList(list);
        if(matches!=1 || hid==INVALID_HANDLE_VALUE) throw "expected one accessible HID MI_00";
        PHIDP_PREPARSED_DATA data=nullptr;
        if(!HidD_GetPreparsedData(hid,&data)) throw "HID descriptors";
        HIDP_CAPS caps{};
        auto status=HidP_GetCaps(data,&caps);
        HidD_FreePreparsedData(data);
        if(status!=HIDP_STATUS_SUCCESS || caps.FeatureReportByteLength!=9) throw "unexpected HID report length";
    }
    void openBulk(){
        dll=LoadLibraryExW(L"libusb0.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
        if(!dll) throw "libusb0.dll missing";
#define USB_PROC(f) api<decltype(&f)>(#f)
        closeDevice=USB_PROC(usb_close);
        release=USB_PROC(usb_release_interface);
        write=USB_PROC(usb_bulk_write);
        USB_PROC(usb_init)();
        if(USB_PROC(usb_find_busses)()<0 || USB_PROC(usb_find_devices)()<0) throw "USB enumeration";
        struct usb_device* found=nullptr;
        for(auto bus=USB_PROC(usb_get_busses)();bus;bus=bus->next)
            for(auto d=bus->devices;d;d=d->next) {
                if(d->descriptor.idVendor!=0x345f || d->descriptor.idProduct!=0x9132) continue;
                if(found) throw "multiple MS displays";
                found=d;
            }
        if(!found || !(dev=USB_PROC(usb_open)(found))) throw "USB open failed";
        if(USB_PROC(usb_set_configuration)(dev,1)<0) throw "USB configuration";
        if(USB_PROC(usb_claim_interface)(dev,3)<0) throw "MI_03 busy";
        claimed=true;
#undef USB_PROC
    }
    Report exchange(Report payload, bool read=false) {
        BYTE b[9]{};
        memcpy(b+1,payload.data(),8);
        if(!HidD_SetFeature(hid,b,sizeof b)) throw "HID SET failed";
        Report result{};
        if(read){
            memset(b,0,sizeof b);
            if(!HidD_GetFeature(hid,b,sizeof b)) throw "HID GET failed";
            memcpy(result.data(),b+1,8);
        }
        return result;
    }
    Report reg(unsigned address) {
        return exchange({0xb5,BYTE(address>>8),BYTE(address)},true);
    }
    std::array<char,33> model(){
        std::array<char,33> id{};
        for(int i=0;i<4;i++){
            auto r=exchange({0xf5,0,0x1f,BYTE(0xe0+i*8)},true);
            memcpy(id.data()+8*i,r.data(),8);
        }
        return id;
    }
    void command(Report payload,unsigned status) {
        exchange(payload);
        Sleep(payload[1]==7 ? 110 : 15);
        for(int i=0;i<40;i++){
            if(!reg(status)[3]) return;
            Sleep(10);
        }
        printf("timeout: command=%02x status=%04x\n",payload[1],status);
        throw "panel not ready";
    }
public:
    Panel()=default;
    Panel(const Panel&)=delete;
    ~Panel(){
        if(claimed) release(dev,3);
        if(dev) closeDevice(dev);
        if(dll) FreeLibrary(dll);
        if(hid!=INVALID_HANDLE_VALUE) CloseHandle(hid);
    }
    void probe(){
        if(mythRunning()) throw MythActive{};
        openHid();
        auto chip=reg(0xf000);
        auto port=reg(0x31)[3];
        auto id=model();
        bool ok=strstr(id.data(),"MCVKA050480*0480")!=nullptr;
        printf("chip %02X %02X %02X port=%u model=%s\n",chip[3],chip[4],chip[5],port,ok?"MCVKA05 480x480":"unknown");
        if(chip[3]!=0xb7 || chip[4]!=0x16 || chip[5]!=0x0a || port!=5 || !ok)
            throw "unrecognized panel, initialization refused";
    }
    void start(){
        openBulk();
        command({0xa6,3,3},0xc558);
        exchange({0xb6,0xde,0xee,1});
        command({0xa6,7,1,2},0xc454);
        command({0xa6,5,0},0xc555);
        reg(0xf004);
        exchange({0xb6,0xf0,4,0x6d});
        model();
        for(auto addr:{0xc424,0xc650,0xc30f,0xff00,0xf000,0x31,0x30,0x32,0x32}) reg(addr);
        for(unsigned i=0;i<128;i+=4) reg(0xc000+i);
        model();
        reg(0x32);
        command({0xa6,5,0},0xc555);
        auto gate=reg(0xf507)[3];
        exchange({0xb6,0xf5,7,BYTE(gate|2)});
        command({0xa6,4,0},0xc555);
        reg(0x32);
        command({0xa6,3,3},0xc558);
        command({0xa6,1,1,0xe0,1,0xe0,0x22},0xc555);
        command({0xa6,2,0x8f,0,1,0xe0,1,0xe0},0xc557);
        command({0xa6,4,1},0xc555);
        exchange({0xb6,0xf2,0x4e,0});
        reg(0x32);
        reg(0xf242);
    }
    void send(Frame& frame,unsigned index){
        int n=write(dev,4,reinterpret_cast<char*>(frame.data()),int(frame.size()),1500);
        if(n!=int(frame.size())) { lcdLog("bulk returned=%d expected=%zu",n,frame.size()); throw "incomplete USB frame"; }
        if(!index){
            auto gate=reg(0xf507)[3];
            exchange({0xb6,0xf5,7,BYTE(gate&~2)});
            command({0xa6,5,1},0xc555);
        }else if(index%30==0) reg(0x32);
    }
};
