#define VK_RENDER
#include "render.h"
#include "metrics.h"
#include "cpu_sensor.h"
#include "theme.h"
#include "media.h"
#include <objidl.h>
#include <gdiplus.h>
#include <deque>
#include <map>

namespace {
using namespace Gdiplus;
constexpr int historySize=60;
constexpr int side=480, bytes=side*side*4;
using Ptr=std::unique_ptr<Bitmap>;
struct Gdi {
    HDC dc=CreateCompatibleDC(nullptr);
    HGDIOBJ old=nullptr;
    HBITMAP bitmap=nullptr;
    BYTE* data=nullptr;
    ULONG_PTR token=0;
    std::map<std::tuple<Str,int,int>,HFONT> fonts;
    Gdi(){
        BITMAPINFO info{};auto& b=info.bmiHeader;
        b.biSize=sizeof b;b.biWidth=side;b.biHeight=-side;b.biPlanes=1;b.biBitCount=32;
        bitmap=CreateDIBSection(dc,&info,DIB_RGB_COLORS,reinterpret_cast<void**>(&data),nullptr,0);
        if(!dc || !bitmap){if(dc) DeleteDC(dc);throw std::runtime_error("Canvas failed");}
        old=SelectObject(dc,bitmap); SetBkMode(dc,TRANSPARENT);
    }
    void graphics(){
        if(token) return;
        GdiplusStartupInput input;
        if(GdiplusStartup(&token,&input,nullptr)!=Ok) throw std::runtime_error("GDI+ startup failed");
    }
    ~Gdi(){
        for(auto& f:fonts) DeleteObject(f.second);
        SelectObject(dc,old);DeleteObject(bitmap);DeleteDC(dc);
        if(token) GdiplusShutdown(token);
    }
    void rect(int x,int y,int w,int h,COLORREF c){
        RECT r{x,y,x+w,y+h};
        SetDCBrushColor(dc,c);FillRect(dc,&r,static_cast<HBRUSH>(GetStockObject(DC_BRUSH)));
    }
    HFONT font(const Item& w){
        auto& f=fonts[{w.font,w.size,w.weight}];
        if(!f) f=CreateFontW(-w.size,0,0,0,w.weight,FALSE,FALSE,FALSE,DEFAULT_CHARSET,
            OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,ANTIALIASED_QUALITY,DEFAULT_PITCH,w.font.c_str());
        return f;
    }
    void fitName(Item& w){
        auto prev=SelectObject(dc,font(w));
        SIZE extent{};
        if(GetTextExtentPoint32W(dc,w.text.c_str(),int(w.text.size()),&extent) && extent.cx>w.w)
            w.size=std::max(6,int(w.size*w.w/extent.cx));
        SelectObject(dc,prev);
    }
    void text(const Item& w,const Str& value,COLORREF c){
        auto f=font(w);
        RECT r{w.x,w.y,w.x+w.w,w.y+w.h};
        auto prev=SelectObject(dc,f);
        SetTextColor(dc,c);
        DrawTextW(dc,value.c_str(),int(value.size()),&r,DT_SINGLELINE|DT_VCENTER|DT_NOPREFIX|
            (w.align==L"center"?DT_CENTER:w.align==L"right"?DT_RIGHT:DT_LEFT));
        SelectObject(dc,prev);
    }
};

Ptr loadImage(const fs::path& path,int w,int h,const Str& fit,COLORREF bg,bool alpha){
    Bitmap src(path.c_str());
    double sw=src.GetWidth(),sh=src.GetHeight();
    if(src.GetLastStatus()!=Ok || sw<1 || sh<1 || sw*sh>67000000)
        throw std::runtime_error("Invalid or oversized image: "+utf8(path.c_str()));
    auto target=std::make_unique<Bitmap>(w,h,PixelFormat32bppPARGB);
    Graphics g(target.get());
    g.Clear(alpha?Color(0,0,0,0):Color(GetRValue(bg),GetGValue(bg),GetBValue(bg)));
    g.SetInterpolationMode(InterpolationModeHighQualityBicubic);
    double k=fit==L"cover"?std::max(w/sw,h/sh):std::min(w/sw,h/sh);
    int dw=fit==L"stretch"?w:std::max(1,int(std::round(sw*k)));
    int dh=fit==L"stretch"?h:std::max(1,int(std::round(sh*k)));
    ImageAttributes attr;attr.SetWrapMode(WrapModeTileFlipXY);
    if(g.DrawImage(&src,Rect((w-dw)/2,(h-dh)/2,dw,dh),0,0,int(sw),int(sh),UnitPixel,&attr)!=Ok)
        throw std::runtime_error("Image decode failed");
    return target;
}
struct Data {
    Sampler sampler;
    Metrics m;
    std::unordered_map<Str,Str> external;
    std::map<Str,std::deque<double>> history;
    void refresh(const Theme& theme){
        m=sampler.read(theme.gpu,theme.vram,theme.gpuPower);
        external.clear();
        if(!theme.external.empty()){
            try{
                auto age=fs::file_time_type::clock::now()-fs::last_write_time(theme.external);
                if(age<=std::chrono::seconds(theme.ttl)){
                    auto doc=jsonDoc(theme.external);
                    size_t i,n;Json key,v;
                    yyjson_obj_foreach(yyjson_doc_get_root(doc.get()),i,n,key,v){
                        if(i>127) break;
                        auto k=L"ext."+wide(yyjson_get_str(key));
                        if(yyjson_is_str(v)) external[k]=wide(yyjson_get_str(v)).substr(0,512);
                        if(yyjson_is_num(v)){
                            wchar_t b[64];swprintf_s(b,L"%.10g",yyjson_get_num(v));external[k]=b;
                        }
                    }
                }
            }catch(const std::exception&){ external.clear(); }
        }
        for(auto& [key,list]:history){
            list.push_back(value(key));
            if(list.size()>historySize) list.pop_front();
        }
    }
    double value(const Str& key)const{
        if(key==L"cpu.temp") return m.cpuTemp;
        if(key==L"gpu.temp") return m.gpuTemp;
        if(key==L"cpu.load") return m.cpuLoad;
        if(key==L"gpu.load") return m.gpuLoad;
        if(key==L"cpu.power") return m.cpuPower;
        if(key==L"gpu.power") return m.gpuPower;
        if(key==L"vram.load") return m.vram;
        if(key==L"vram.used") return m.vramUsed;
        if(key==L"vram.total") return m.vramTotal;
        if(key==L"ram.load") return m.ram;
        if(key==L"ram.used") return m.used;
        if(key==L"ram.total") return m.total;
        auto it=external.find(key);
        if(it!=external.end()){
            wchar_t* end=nullptr;
            auto v=wcstod(it->second.c_str(),&end);
            if(end!=it->second.c_str() && !*end && std::isfinite(v)) return v;
        }
        return NAN;
    }
    Str expand(const Item& w)const{
        Str s=w.text.empty()&&!w.key.empty()?L"{value}":w.text, out;
        size_t i=0;
        while(i<s.size()){
            auto a=s.find(L'{',i);
            auto b=a==Str::npos?Str::npos:s.find(L'}',a+1);
            if(b==Str::npos){out+=s.substr(i);break;}
            out+=s.substr(i,a-i);
            auto key=s.substr(a+1,b-a-1);
            if(key==L"value") key=w.key;
            const auto& t=m.time;
            wchar_t buf[80]{};
            if(key==L"time") swprintf_s(buf,L"%02u:%02u:%02u",t.wHour,t.wMinute,t.wSecond);
            else if(key==L"hhmm") swprintf_s(buf,L"%02u:%02u",t.wHour,t.wMinute);
            else if(key==L"date") swprintf_s(buf,L"%04u.%02u.%02u",t.wYear,t.wMonth,t.wDay);
            else{
                auto v=value(key);
                if(std::isfinite(v) && fabs(v)<1e12) swprintf_s(buf,L"%.*f",w.decimals,v);
                else if(auto it=external.find(key);it!=external.end()) out+=it->second;
                else out+=L"--";
            }
            out+=buf;i=b+1;
        }
        return out;
    }
};

Color rgb(COLORREF c,BYTE a=255){return Color(a,GetRValue(c),GetGValue(c),GetBValue(c));}
Str compactName(Str name){
    for(auto token:{L"(R)",L"(TM)",L"®",L"™",L"AMD ",L"NVIDIA ",L"GeForce ",L"Radeon RX",L"Intel "}){
        auto pos=name.find(token);
        if(pos!=Str::npos) name.replace(pos,wcslen(token),wcscmp(token,L"Radeon RX")==0?L"RX":L"");
    }
    auto generation=name.find(L" Gen Core ");
    if(generation!=Str::npos) name.erase(0,generation+5);
    if(name.starts_with(L"Core ")) name.erase(0,5);
    for(auto suffix:{L" CPU",L" Processor",L" with ",L" @ ",L" Laptop GPU",L" Graphics"}){
        auto pos=name.find(suffix);
        if(pos!=Str::npos) name.resize(pos);
    }
    auto cores=name.find(L"-Core");
    if(cores!=Str::npos){
        auto pos=name.rfind(L' ',cores);
        if(pos!=Str::npos) name.resize(pos);
    }
    while(name.starts_with(L' ')) name.erase(0,1);
    while(name.ends_with(L' ')) name.pop_back();
    return name.empty()?L"--":name;
}
struct Renderer {
    Gdi canvas;
    Theme theme;
    Data data;
    std::map<const Item*,Ptr> images;
    std::vector<Ptr> backgrounds;
    std::unique_ptr<Movie> movie;
    bool redraw=false;
    int force=-1, active=-1, normal=-1;
    ULONGLONG switched=0, nextSample=0, started=0;
    explicit Renderer(const fs::path& file,const wchar_t* json,int page):theme(file,json),force(page){
        if(page>=int(theme.pages.size())) throw std::runtime_error("Invalid page");
        // Resolve model tokens once, before the first frame.
        Str cpuName,gpuName;
        auto resolve=[](Str& text,const Str& token,Str& cache,auto getName){
            auto pos=text.find(token);
            if(pos==Str::npos) return;
            if(cache.empty()) cache=compactName(getName());
            do{
                text.replace(pos,token.size(),cache);
                pos=text.find(token,pos+cache.size());
            }while(pos!=Str::npos);
        };
        unsigned long long budget=0;
        for(auto& p:theme.pages){
            Ptr image;
            if(!p.movie && !p.background.empty()){
                canvas.graphics(); image=loadImage(p.background,side,side,p.fit,p.fill,false);
                budget+=bytes;
            }
            backgrounds.push_back(std::move(image));
            for(auto& w:p.items){
                if(w.visible){
                    bool model=w.text==L"{cpu.name}" || w.text==L"{gpu.name}";
                    resolve(w.text,L"{cpu.name}",cpuName,[]{return wide(CpuBrand{}.name);});
                    resolve(w.text,L"{gpu.name}",gpuName,[&]{return data.sampler.gpuName();});
                    if(model) canvas.fitName(w);
                    p.dynamic|=!w.key.empty() || w.text.find(L'{')!=Str::npos;
                    theme.gpu|=w.key==L"gpu.temp" || w.key==L"gpu.load" ||
                        w.text.find(L"{gpu.temp}")!=Str::npos || w.text.find(L"{gpu.load}")!=Str::npos;
                    theme.gpuPower|=w.key==L"gpu.power" || w.text.find(L"{gpu.power}")!=Str::npos;
                }
                if(w.type==L"graph") data.history[w.key];
                if(w.type==L"image"){
                    budget+=4ULL*w.w*w.h;
                    if(budget>32*1024*1024) throw std::runtime_error("Image cache over 32 MiB");
                    canvas.graphics();images[&w]=loadImage(w.image,w.w,w.h,L"stretch",0,true);
                }
            }
        }
    }
    int select(ULONGLONG tick){
        if(force>=0) return force;
        int count=int(theme.pages.size());
        for(int i=0;i<count;++i){
            auto& p=theme.pages[i];
            if(!p.when.empty() && data.value(p.when)>=p.above) return i;
        }
        if(normal<0 || tick-switched>=1000ULL*theme.pages[normal].seconds){
            do{normal=(normal+1)%count;}while(!theme.pages[normal].when.empty());
            switched=tick;
        }
        return normal;
    }
    void animate(const Page& p,double time){
        canvas.graphics(); Graphics g(canvas.dc);g.SetSmoothingMode(SmoothingModeAntiAlias);
        if(p.animation==L"wave"){
            for(int j=0;j<12;j++){
                PointF points[81];
                for(int i=0;i<=80;i++){
                    auto y=342+8*j+29*sin(i*.083+time+j*.15)+13*cos(i*.12-time*.8);
                    points[i]=PointF(float(i*6),float(y));
                }
                Pen pen(Color(BYTE(150-9*j),55,214,223),1.6f);
                g.DrawLines(&pen,points,81);
            }
        }else if(p.animation==L"orbit"){
            for(int j=0;j<3;j++){
                Pen pen(Color(130,84,211,238),2.f);
                g.DrawArc(&pen,8+9*j,8+9*j,464-18*j,464-18*j,float(time*(30+10*j)+j*120),122.f);
            }
        }else{
            int y=int(fmod(time*95.,560.));
            for(int j=0;j<32;j++){
                Pen pen(Color(BYTE(96-3*j),67,196,250));g.DrawLine(&pen,0,y-j,480,y-j);
            }
        }
    }
    // Blend each column up to the interpolated edge. No gradient bitmap or per-frame allocation.
    void shade(const Item& w,COLORREF ink,const PointF* points,int count,int baseline){
        GdiFlush();
        const int peak=(255*w.fillOpacity+50)/100;
        int segment=1;
        for(int x=int(std::ceil(points[0].X));x<=points[count-1].X;x++){
            while(segment<count-1 && points[segment].X<x)++segment;
            auto a=points[segment-1],b=points[segment];
            if(b.X<=a.X)continue;
            float height=baseline-(a.Y+(b.Y-a.Y)*(x-a.X)/(b.X-a.X));
            if(height<=0)continue;
            float step=peak*.8f/height;
            for(int j=0;j<height;j++){
                auto pixel=canvas.data+4*((baseline-j)*side+x);
                int alpha=int(peak*.2f+j*step);
                pixel[0]+=((int(GetBValue(ink))-pixel[0])*alpha)>>8;
                pixel[1]+=((int(GetGValue(ink))-pixel[1])*alpha)>>8;
                pixel[2]+=((int(GetRValue(ink))-pixel[2])*alpha)>>8;
            }
        }
    }
    void drawItem(const Item& w){
        if(!w.visible) return;
        auto v=data.value(w.key);
        auto ink=v>=w.warn?w.alert:w.ink;
        auto ratio=[&](double n){return std::clamp((n-w.min)/(w.max-w.min),0.,1.);};
        if(w.type==L"text"){
            auto label=data.expand(w);
            if(w.key.ends_with(L".temp") && w.text==L"{value}" && label.size()>2 && w.w<w.size*2){
                auto compact=w;
                compact.size=std::max(6,int(w.w*1.65/label.size()));
                canvas.text(compact,label,ink);
            }else canvas.text(w,label,ink);
        }
        else if(w.type==L"rect") canvas.rect(w.x,w.y,w.w,w.h,ink);
        else if(w.type==L"bar"){
            canvas.rect(w.x,w.y,w.w,w.h,w.track);
            if(std::isfinite(v)) canvas.rect(w.x,w.y,int(std::round(w.w*ratio(v))),w.h,ink);
        }else{
            canvas.graphics();
            Graphics g(canvas.dc);
            g.SetClip(Rect(w.x,w.y,w.w,w.h));
            g.SetSmoothingMode(SmoothingModeAntiAlias);
            if(w.type==L"image") g.DrawImage(images.at(&w).get(),w.x,w.y,w.w,w.h);
            else if(w.type==L"ring"){
                float width=float(std::min({w.w,w.h,w.thickness}));
                auto d=std::min(w.w,w.h)-width-2;
                if(d<=0) return;
                RectF box(w.x+(w.w-d)/2,w.y+(w.h-d)/2,d,d);
                Pen base(rgb(w.track),width), pen(rgb(ink),width);
                g.DrawEllipse(&base,box);
                pen.SetLineCap(LineCapRound,LineCapRound,DashCapRound);
                if(std::isfinite(v) && ratio(v)>0) g.DrawArc(&pen,box,-90.f,float(360*ratio(v)));
            }else{
                auto& h=data.history.at(w.key);
                Pen pen(rgb(ink),float(w.thickness));
                // Two spare points close each continuous run at the baseline.
                PointF points[historySize+2];
                int count=0;
                const float baseline=float(w.y+w.h-2);
                auto flush=[&](){
                    if(count>=2){
                        if(w.gradient && w.fillOpacity && w.h>4){
                            shade(w,ink,points,count,int(baseline));
                            pen.SetLineJoin(LineJoinRound);
                        }else if(w.fillOpacity){
                            points[count]=PointF(points[count-1].X,baseline);
                            points[count+1]=PointF(points[0].X,baseline);
                            SolidBrush fill(rgb(ink,BYTE((255*w.fillOpacity+50)/100)));
                            g.FillPolygon(&fill,points,count+2);
                        }
                        g.DrawLines(&pen,points,count);
                    }
                    count=0;
                };
                for(size_t j=0;j<h.size();j++){
                    if(!std::isfinite(h[j])){flush();continue;}
                    points[count++]=PointF(float(w.x+(historySize-h.size()+j)*(w.w-1)/double(historySize-1)),float(w.y+2+(w.h-4)*(1.-ratio(h[j]))));
                }
                flush();
            }
        }
    }
    int draw(){
        auto tick=GetTickCount64();
        if(tick>=nextSample){data.refresh(theme);nextSample=tick+950;}
        int index=select(tick);
        auto& p=theme.pages[index];
        bool change=index!=active;
        if(change){
            movie.reset();started=tick;
            if(p.movie) movie=std::make_unique<Movie>(p.background.wstring(),p.fps,p.fit);
            active=index;
        }
        bool motion=p.movie || !p.animation.empty();
        if(!change && !redraw && !p.dynamic && !motion) return theme.pages.size()==1?2000:1000;
        redraw=false;
        if(movie) movie->read(canvas.data);
        else if(auto& bg=backgrounds[index]){
            Graphics g(canvas.dc);g.DrawImage(bg.get(),0,0,side,side);
        }else canvas.rect(0,0,side,side,p.fill);
        if(!p.animation.empty()) animate(p,(tick-started)/1000.);
        for(auto& w:p.items) drawItem(w);
        GdiFlush();
        return motion?int(std::round(1000./p.fps)):(!p.dynamic && theme.pages.size()==1?2000:1000);
    }
};
void report(wchar_t* error,const std::exception& e){
    if(!MultiByteToWideChar(CP_UTF8,0,e.what(),-1,error,512)) wcscpy_s(error,512,L"Rendering error");
}
}
void* vk_open(const wchar_t* path,const wchar_t* text,int page,wchar_t* error){
    try{return new Renderer(path,text,page);}
    catch(const std::exception& e){report(error,e);return nullptr;}
}
int vk_draw(void* ctx,const void** pixels,int* page,wchar_t* error){
    try{
        auto& r=*static_cast<Renderer*>(ctx);
        int delay=r.draw();*pixels=r.canvas.data;*page=r.active;
        return delay;
    }catch(const std::exception& e){report(error,e);return -1;}
}
void vk_close(void* ctx){delete static_cast<Renderer*>(ctx);}
bool vk_move(void* ctx,int page,int layer,int x,int y,int w,int h){
    auto& r=*static_cast<Renderer*>(ctx);
    if(r.active!=page || page<0 || layer<0 || r.movie || x<0 || y<0 || w<1 || h<1 ||
       x>480-w || y>480-h || size_t(layer)>=r.theme.pages[page].items.size()) return false;
    auto& item=r.theme.pages[page].items[layer];
    item.x=x;item.y=y;item.w=w;item.h=h;
    r.redraw=true;
    return true;
}
void vk_vram(void* ctx,double* v){
    auto& m=static_cast<Renderer*>(ctx)->data.m;
    v[0]=m.vram;v[1]=m.vramUsed;v[2]=m.vramTotal;
}
void vk_values(void* ctx,double* v){
    auto& m=static_cast<Renderer*>(ctx)->data.m;
    double values[]={m.cpuTemp,m.cpuLoad,m.gpuTemp,m.gpuLoad,m.ram,m.used,m.total};
    memcpy(v,values,sizeof values);
}





void vk_power(void* ctx,double* v){
    auto& m=static_cast<Renderer*>(ctx)->data.m;
    v[0]=m.cpuPower;v[1]=m.gpuPower;
}
