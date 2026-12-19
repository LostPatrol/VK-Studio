#pragma once
#include <yyjson.h>
#include <filesystem>
#include <string>
#include <memory>
#include <vector>
#include <unordered_map>
#include <cmath>
#include <stdexcept>
#include <algorithm>
namespace fs=std::filesystem;
using Str=std::wstring;
using Json=yyjson_val*;
using Doc=std::unique_ptr<yyjson_doc,decltype(&yyjson_doc_free)>;

static Str wide(const char* s){
    if(!s || !*s) return {};
    int n=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,s,-1,nullptr,0);
    if(!n) throw std::runtime_error("Invalid UTF-8");
    Str out(n,0); MultiByteToWideChar(CP_UTF8,0,s,-1,out.data(),n);
    out.pop_back();return out;
}
static std::string utf8(const wchar_t* s){
    int n=WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,s,-1,nullptr,0,nullptr,nullptr);
    if(!n) throw std::runtime_error("Invalid Unicode");
    std::string out(n,0);WideCharToMultiByte(CP_UTF8,0,s,-1,out.data(),n,nullptr,nullptr);
    out.pop_back();return out;
}
static Doc jsonDoc(const fs::path& file,const wchar_t* text=nullptr){
    std::string bytes;
    if(text) bytes=utf8(text);
    else{
        FILE* f=nullptr;
        if(_wfopen_s(&f,file.c_str(),L"rb")) throw std::runtime_error("Cannot open JSON file");
        std::unique_ptr<FILE,decltype(&fclose)> fp(f,&fclose);
        fseek(f,0,SEEK_END);long n=ftell(f);rewind(f);
        if(n<1 || n>1048576) throw std::runtime_error("JSON file empty or over 1 MiB");
        bytes.resize(n);
        if(fread(bytes.data(),1,n,f)!=size_t(n)) throw std::runtime_error("JSON read failed");
    }
    if(bytes.starts_with("\xef\xbb\xbf")) bytes.erase(0,3);
    yyjson_read_err err{};
    Doc doc(yyjson_read_opts(bytes.data(),bytes.size(),0,nullptr,&err),yyjson_doc_free);
    if(!doc) throw std::runtime_error("JSON byte "+std::to_string(err.pos)+": "+err.msg);
    if(!yyjson_is_obj(yyjson_doc_get_root(doc.get()))) throw std::runtime_error("JSON object required");
    return doc;
}
static Str str(Json obj,const char* k,const wchar_t* def=L""){
    auto v=yyjson_obj_get(obj,k);
    if(!v) return def;
    if(!yyjson_is_str(v)) throw std::runtime_error(std::string(k)+" must be text");
    return wide(yyjson_get_str(v));
}
static double number(Json obj,const char* k,double def,double min=-1e6,double max=1e6){
    auto v=yyjson_obj_get(obj,k);
    if(!v) return def;
    double n=yyjson_get_num(v);
    if(!yyjson_is_num(v) || !(n>=min && n<=max)) throw std::runtime_error(std::string(k)+" outside range");
    return n;
}
static int integer(Json obj,const char* k,int def,int min,int max){
    double v=number(obj,k,def,min,max);
    if(v!=int(v)) throw std::runtime_error(std::string(k)+" must be integer");
    return int(v);
}
static COLORREF color(Json obj,const char* k,COLORREF def){
    auto s=str(obj,k);
    if(s.empty()) return def;
    if(s.size()!=7 || s[0]!='#' || s.find_first_not_of(L"0123456789ABCDEFabcdef",1)!=Str::npos)
        throw std::runtime_error(std::string(k)+" needs #RRGGBB");
    unsigned long c=wcstoul(s.c_str()+1,nullptr,16);
    return RGB(c>>16,(c>>8)&255,c&255);
}
static bool oneOf(const Str& s,std::initializer_list<const wchar_t*> values){
    return std::find(values.begin(),values.end(),s)!=values.end();
}
static bool metricKey(const Str& key){
    return oneOf(key,{L"cpu.temp",L"cpu.load",L"cpu.power",L"gpu.power",L"gpu.temp",L"gpu.load",L"ram.load",L"ram.used",L"ram.total",L"vram.load",L"vram.used",L"vram.total"}) ||
        (key.starts_with(L"ext.") && key.size()>4);
}
static fs::path localPath(const fs::path& base,const Str& value,bool required){
    if(value.empty()) return {};
    auto p=(base/fs::path(value)).lexically_normal();
    auto name=p.wstring();
    if(!p.is_absolute() || name.starts_with(L"\\\\") || name.find(L'"')!=Str::npos ||
       name.find(L':',2)!=Str::npos || (required && !fs::is_regular_file(p)))
        throw std::runtime_error("Expected local file: "+utf8(value.c_str()));
    return p;
}
struct Item {
    Str type,text,key,font,align;
    fs::path image;
    int x,y,w,h,size,weight,thickness,decimals,fillOpacity;
    double min,max,warn;
    COLORREF ink,track,alert;
    bool visible,gradient;
    explicit Item(Json o){
        type=str(o,"type",L"text");
        if(!oneOf(type,{L"text",L"bar",L"ring",L"graph",L"rect",L"image"})) throw std::runtime_error("Unknown item type");
        text=str(o,"text");key=str(o,"key");font=str(o,"font",L"Segoe UI");align=str(o,"align",L"left");
        if(!oneOf(align,{L"left",L"center",L"right"})) throw std::runtime_error("Unknown alignment");
        x=integer(o,"x",0,0,479);y=integer(o,"y",0,0,479);
        w=integer(o,"w",480-x,1,480-x);h=integer(o,"h",480-y,1,480-y);
        size=integer(o,"size",24,6,300);weight=integer(o,"weight",600,100,900);
        fillOpacity=type==L"graph"?integer(o,"fillOpacity",0,0,100):0;
        thickness=integer(o,"thickness",4,1,100);decimals=integer(o,"decimals",0,0,3);
        min=number(o,"min",0);max=number(o,"max",100);warn=number(o,"warn",1e9);
        if(min>=max) throw std::runtime_error("min must be below max");
        if((!key.empty() || oneOf(type,{L"bar",L"ring",L"graph"})) && !metricKey(key))
            throw std::runtime_error("Unknown metric key");
        ink=color(o,"color",RGB(245,248,255));track=color(o,"track",RGB(41,50,62));alert=color(o,"alert",RGB(255,89,66));
        gradient=yyjson_is_true(yyjson_obj_get(o,"gradient"));
        visible=!yyjson_is_false(yyjson_obj_get(o,"visible"));
    }
};
struct Page {
    Str name,fit,animation,when;
    fs::path background;
    COLORREF fill;
    int seconds,fps;
    double above;
    bool movie=false, dynamic=false;
    std::vector<Item> items;
    Page(Json p,const fs::path& base){
        if(!yyjson_is_obj(p)) throw std::runtime_error("Expected page object");
        name=str(p,"name",L"Display");fill=color(p,"color",RGB(11,16,24));
        background=localPath(base,str(p,"background"),true);
        fit=str(p,"fit",L"cover");
        if(!oneOf(fit,{L"cover",L"contain",L"stretch"})) throw std::runtime_error("Bad image fit");
        auto ext=background.extension().wstring();
        for(auto& c:ext) c=wchar_t(towlower(c));
        movie=oneOf(ext,{L".mp4",L".m4v",L".mov",L".mkv",L".avi",L".webm",L".gif"});
        animation=str(p,"animation");
        if(!oneOf(animation,{L"",L"orbit",L"wave",L"scan"})) throw std::runtime_error("Bad animation");
        seconds=integer(p,"seconds",12,1,86400);
        fps=integer(p,"fps",10,1,30);
        when=str(p,"when");above=number(p,"above",80);
        if(!when.empty() && !metricKey(when)) throw std::runtime_error("Bad page condition");
        auto arr=yyjson_obj_get(p,"items");
        if(!yyjson_is_arr(arr) || yyjson_arr_size(arr)>128) throw std::runtime_error("items: expected array, max 128");
        size_t i,n;Json item;
        yyjson_arr_foreach(arr,i,n,item){
            if(!yyjson_is_obj(item)) throw std::runtime_error("Invalid item");
            auto& layer=items.emplace_back(item);
            if(layer.type==L"image"){
                layer.image=localPath(base,str(item,"file"),true);
                if(layer.image.empty()) throw std::runtime_error("Image layer needs file");
            }
        }
    }
};
struct Theme {
    std::vector<Page> pages;
    fs::path external;
    int ttl=10;
    bool gpu=false,vram=false,gpuPower=false;
    Theme(const fs::path& file,const wchar_t* text){
        auto doc=jsonDoc(file,text);
        auto root=yyjson_doc_get_root(doc.get());
        auto base=fs::absolute(file).parent_path();
        external=localPath(base,str(root,"external"),false);
        ttl=integer(root,"ttl",10,1,86400);
        auto arr=yyjson_obj_get(root,"pages");
        if(!yyjson_arr_size(arr) || yyjson_arr_size(arr)>16) throw std::runtime_error("Expected 1..16 pages");
        size_t i,n;Json item;
        bool normal=false;
        yyjson_arr_foreach(arr,i,n,item){
            auto& p=pages.emplace_back(item,base);
            normal|=p.when.empty();
            vram|=p.when.starts_with(L"vram.");
            for(auto& w:p.items) vram|=w.visible&&(w.key.starts_with(L"vram.") || w.text.find(L"{vram.")!=Str::npos);
            gpu|=p.when==L"gpu.temp" || p.when==L"gpu.load";
            gpuPower|=p.when==L"gpu.power";
        }
        if(!normal) throw std::runtime_error("At least one unconditional page is required");
    }
};


