using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

partial class Studio {
    static string home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VK Studio");
    static string Projects=>Path.Combine(home,"Projects");
    static string Entry=>Path.Combine(home,"Display","current.json");
    static bool isolated;
    readonly DispatcherTimer sync=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(700) };
    string published="",display="",source="";
    bool connected,closed;
    static bool Same(string a,string b)=>String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    static bool Project(string file)=>Same(Path.GetExtension(file),".vkstudio");
    static string Flat(Theme t){
        string json=js.Serialize(FieldsOf(t,true));
        if(Encoding.UTF8.GetByteCount(json)>1048576)throw new Exception("发布主题超过 1 MiB，请减少图层或页面");
        return json;
    }
    static Theme Parse(string json){
        var t=js.Deserialize<Theme>(json);
        if(t?.pages==null || t.pages.Count<1 || t.pages.Count>16)throw new Exception("需要 1–16 个页面");
        foreach(var p in t.pages){
            if(p?.items==null || p.items.Count>128 || p.items.Contains(null))throw new Exception("图层缺失或超过 128 层");
            foreach(var w in p.items){
                if(w.w==-1)w.w=480-w.x;
                if(w.h==-1)w.h=480-w.y;
            }
        }
        return t;
    }
    static void Atomic(string file,string text){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(tmp,text,new UTF8Encoding(false));
            if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static string Hash(Stream input){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
    }
    static string Hash(string s){using(var m=new MemoryStream(Encoding.UTF8.GetBytes(s)))return Hash(m);}
    static bool Video(string s)=>new[]{".gif",".mp4",".webm",".mkv",".mov",".avi",".m4v"}.Contains(Path.GetExtension(s)?.ToLowerInvariant());
    static bool Photo(string s)=>new[]{".png",".jpg",".jpeg",".bmp"}.Contains(Path.GetExtension(s)?.ToLowerInvariant());
    static void CheckAsset(string file,bool background){
        if(!Photo(file)&&!(background&&Video(file)))throw new Exception("不支持的素材格式  "+file);
        if(!File.Exists(file))throw new Exception("找不到素材，请重新选择  "+file);
    }
    static void MapAssets(Theme t,Func<string,bool,string> map){
        foreach(var p in t.pages){
            if(!String.IsNullOrEmpty(p.background))p.background=map(p.background,true);
            foreach(var w in p.items)if(w.type=="image")w.file=map(w.file,false);
        }
    }
    static string Persist(string file,bool bg){
        CheckAsset(file,bg);
        string dir=Path.Combine(Path.GetDirectoryName(Entry),"assets");
        Directory.CreateDirectory(dir);
        using(var src=File.OpenRead(file)){
            string id=Hash(src);
            string dest=Path.Combine(dir,id+Path.GetExtension(file).ToLowerInvariant());
            if(!File.Exists(dest)){
                string tmp=dest+"."+Guid.NewGuid().ToString("N");
                try{src.Position=0;using(var f=File.Create(tmp))src.CopyTo(f);File.Move(tmp,dest);}
                finally{if(File.Exists(tmp))File.Delete(tmp);}
            }else using(var f=File.OpenRead(dest))if(Hash(f)!=id)throw new IOException("发布素材损坏  "+dest);
            return Relative(Entry,dest);
        }
    }
    static void Trial(string file,Theme t,string json){
        var err=new StringBuilder(512);
        for(int i=0;i<t.pages.Count;i++){
            IntPtr test=vk_open(file,json,i,err);
            if(test==IntPtr.Zero)throw new Exception("主题校验失败  "+err);
            try{
                IntPtr pixels;int index;
                if(vk_draw(test,out pixels,out index,err)<=0)throw new Exception("第 "+(i+1)+" 页试绘失败  "+err);
            }finally{vk_close(test);}
        }
    }
    void Suspend(){timer.Stop();if(ctx!=IntPtr.Zero){vk_close(ctx);ctx=IntPtr.Zero;}}
    void SerialPreview(Action work){
        bool movie=hasMovie||theme.pages.Any(p=>Video(p.background));
        if(movie)Suspend();
        try{work();}finally{if(movie&&!closed)Reload();}
    }
    bool Save(bool copy){
        RequireValid();string target=path;
        if(copy || !Project(path) || saved==""){
            Directory.CreateDirectory(Projects);
            var d=new SaveFileDialog{Title="保存编辑草稿",InitialDirectory=Projects,FileName=Path.GetFileNameWithoutExtension(path)+".vkstudio",Filter="Studio 草稿|*.vkstudio"};
            if(d.ShowDialog(win)!=true)return false;
            target=d.FileName;
        }
        if(!Project(target))throw new Exception("草稿请使用 .vkstudio 扩展名");
        if(!isolated&&Running("vk-lcd")){
            string active=ActivePath();
            if(Same(active,target)||(!Path.IsPathRooted(active)&&Same(Path.GetFileName(active),Path.GetFileName(target))))
                throw new Exception("显示进程正在读取同名文件，请另存草稿");
        }
        var output=Copy(theme);
        if(!Same(target,path))Relocate(output,path,target);
        SerialPreview(()=>Trial(target,output,Flat(output)));
        Atomic(target,js.Serialize(output));
        if(!Same(target,path)){RebaseHistory(undo,target);RebaseHistory(redo,target);var indexes=chosen.Select(w=>Page.items.IndexOf(w)).ToArray();theme=output;path=target;Choose(indexes.Where(i=>i>=0).Select(i=>Page.items[i]));Populate();}
        saved=Json();Title();Status("草稿已保存  "+path);Remember(path);return true;
    }
    void RebaseHistory(Stack<string> stack,string target){
        var old=stack.ToArray();stack.Clear();
        foreach(var s in old.Reverse()){var t=Parse(s);Relocate(t,path,target);stack.Push(js.Serialize(t));}
    }
    void Remember(string file){RememberProject(file);}
    partial void RememberProject(string file);
    bool Publish(){
        RequireValid();var draft=Copy(theme);
        MapAssets(draft,(s,b)=>Persist(Local(path,s),b));
        if(!String.IsNullOrEmpty(draft.external)){
            draft.external=Local(path,draft.external);
            if(draft.external.StartsWith(Path.GetTempPath(),StringComparison.OrdinalIgnoreCase) ||
               Same(draft.external,Entry))throw new Exception("外部数据需指向独立持久路径，请移出临时目录");
        }
        string json=Flat(draft);
        string name=Path.GetFileNameWithoutExtension(path);
        bool changed=!File.Exists(Entry)||File.ReadAllText(Entry)!=json;
        if(changed){
            SerialPreview(()=>Trial(Entry,draft,json));
            Atomic(Entry,json);
        }
        published=name;
        try{
            string record=Hash(json)+"\n"+name;
            if(!File.Exists(Entry+".info")||File.ReadAllText(Entry+".info")!=record)Atomic(Entry+".info",record);
        }catch(Exception){published="已发布，名称未记录";}
        return changed;
    }
    static bool Running(string name){
        var found=Process.GetProcessesByName(name);
        foreach(var p in found)p.Dispose();
        return found.Length>0;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string cmd,out int n);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    // The renderer fixes the entry path at startup. Never reuse a result across processes.
    static int knownPid;
    static long knownStart;
    static string knownPath;
    static string ActivePath(){
        var processes=Process.GetProcessesByName("vk-lcd");
        try{
            // Offline bench/preview instances share the executable name but never own the panel.
            foreach(var process in processes){
                try{
                    if(process.Id==knownPid&&process.StartTime.ToFileTimeUtc()==knownStart&&!process.HasExited)
                        return knownPath;
                }catch(InvalidOperationException){continue;}
            }
            foreach(var process in processes){
                try{
                    var start=process.StartTime.ToFileTimeUtc();
                    var path=ReadCommandPath(process.Id);
                    if(path==""||process.HasExited)continue;
                    knownPid=process.Id;knownStart=start;knownPath=path;return path;
                }catch(InvalidOperationException){continue;}
            }
            return "";
        }finally{foreach(var process in processes)process.Dispose();}
    }
    static string ReadCommandPath(int pid){
        using(var q=new ManagementObjectSearcher("SELECT CommandLine,ExecutablePath FROM Win32_Process WHERE ProcessId="+pid))
        using(var rows=q.Get()){
            if(rows.Count!=1)return "";
            foreach(ManagementObject row in rows){
                if(!Same(row["ExecutablePath"] as string,Path.Combine(bin,"vk-lcd.exe")))return "";
                string cmd=row["CommandLine"] as string;
                if(String.IsNullOrEmpty(cmd))return "";
                int n;var ptr=CommandLineToArgvW(cmd,out n);
                if(ptr==IntPtr.Zero)return "";
                try{
                    Func<int,string> arg=i=>Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr,i*IntPtr.Size));
                    if(n>=3&&arg(1)=="run")return arg(2);
                }finally{LocalFree(ptr);}
            }
        }
        return "";
    }
    void Inspect(){
        connected=false;source="";published="";
        if(File.Exists(Entry+".info")&&File.Exists(Entry)){
            var meta=File.ReadAllLines(Entry+".info");
            if(meta.Length==2&&Hash(File.ReadAllText(Entry))==meta[0])published=meta[1];
        }
        bool active=Running("vk-lcd");
        if(active)try{source=ActivePath();}catch(Exception){source="";}
        connected=active&&Same(source,Entry);
        display=!active?"显示未运行":connected?"显示进程运行 · "+(published==""?"管理入口":published):"显示进程运行 · "+(source==""?"来源未知":Path.GetFileName(source));
        Find<Button>("Take").IsEnabled=active&&!connected&&source!="";
        Find<Button>("Take").ToolTip=active&&source==""?"无法核实来源，请刷新状态":active&&!connected?"仅首次从旧路径迁移时使用，会请求单独停止显示":"当前无需切换显示入口";
        ToolTipService.SetShowOnDisabled(Find<Button>("Take"),true);
        if(!connected)Find<CheckBox>("Sync").IsChecked=false;
        string state=display+"   /   "+(Running("vk-cpu")?"测温进程运行":"测温未运行")+"   /   实屏未确认";
        var t=Find<TextBlock>("Device");t.Text=state;t.ToolTip=state+"\n启动参数  "+source+"\n已发布  "+(published==""?"无记录":published);
        Find<CheckBox>("Sync").IsEnabled=connected;
        Find<CheckBox>("Sync").ToolTip=connected?"修改提交后等待 700 毫秒再发布，打开其他文件会关闭同步":"需先用 Studio 的发布入口启动显示";
    }
    void Apply(bool automatic=false){
        sync.Stop();
        if(dragging||closed)return;
        RequireValid();
        Inspect();
        if(automatic&&(!connected||Find<CheckBox>("Sync").IsChecked!=true))return;
        if(isolated)throw new Exception("隔离模式禁止接管实屏");
        if(Running("vk-lcd")&&!connected){
            Status("当前显示直读其他路径。首次接管请点「切换入口」查看步骤。原文件未改动。",true);return;
        }
        if(Running("MythCool")||Running("MythCoolLite"))throw new Exception("请先从托盘退出原厂程序");
        if(!automatic&&!Running("vk-cpu")){
            var json=Flat(theme);
            if(json.Contains("cpu.temp")||json.Contains("cpu.power")){
                if(MessageBox.Show(win,"此主题需要 CPU 温度或功耗。是否启动独立采集程序？需要管理员权限，选否将显示 --。","测温",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                    StartTool("vk-cpu","run",true).Dispose();
            }
        }
        bool changed=Publish();
        if(!connected){
            if(Running("vk-lcd"))throw new Exception("检测到新的显示进程，未重复启动，请刷新状态");
            var started=StartTool("vk-lcd","run \""+Entry+"\"");
            using(started){
                if(!started.HasExited){
                    knownPid=started.Id;knownStart=started.StartTime.ToFileTimeUtc();knownPath=Entry;
                }
            }
            var once=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
            once.Tick+=(s,e)=>{once.Stop();if(!closed)Safe(()=>{Inspect();if(!connected)Status("未连接管理入口，请检查 USB、原厂进程和主题",true);});};once.Start();
        }
        Inspect();Status(changed?"文件已发布 · 请观察实屏":"内容相同 · 未重写发布文件");
    }
    void Stop(bool lcdOnly){
        if(isolated)return;
        var message=lcdOnly?"当前程序只能在启动时指定文件。是否仅停止显示进程？屏幕会短暂回到厂标，测温保持运行。停止后请点「应用到屏幕」启用管理入口。":"停止显示及测温？屏幕会回到厂标，其他读取该温度的程序也会失去数据。";
        if(MessageBox.Show(win,message,"确认停止",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        sync.Stop();Find<CheckBox>("Sync").IsChecked=false;
        if(Running("vk-lcd"))StartTool("vk-lcd","stop").Dispose();
        if(!lcdOnly&&Running("vk-cpu"))StartTool("vk-cpu","stop").Dispose();
        Status("已请求停止，请稍后刷新状态");
    }
    void SetupPublish(){
        On("Start",()=>Apply());On("Stop",()=>Stop(false));On("Take",()=>Stop(true));On("Inspect",()=>{Inspect();Status(connected?"已识别管理入口 · 可应用或开启实时同步":display);});
        sync.Tick+=(s,e)=>{
            sync.Stop();
            if(closed||dragging||Find<CheckBox>("Sync").IsChecked!=true)return;
            Safe(()=>{if(isolated){Publish();testFlushes++;}else Apply(true);});
        };
        Find<CheckBox>("Sync").Unchecked+=(s,e)=>sync.Stop();
        win.Activated+=(s,e)=>Safe(Inspect);
        Safe(Inspect);
    }
}


