using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

public class Preferences {
    public List<string> recent=new List<string>(),stars=new List<string>();
    public string accent="#57E4C7";
    public bool effects=true;
}
partial class Studio {
    Preferences prefs=new Preferences();
    static string Settings=>Path.Combine(home,"studio.settings");
    static string[] Builtins=>new[]{"dashboard","orbit","rotation","paper"}.Select(s=>Path.Combine(folder,s+".json")).ToArray();
    void ReadPrefs(){
        if(!File.Exists(Settings))return;
        try{
            var data=js.Deserialize<Preferences>(File.ReadAllText(Settings));
            if(data?.recent!=null&&data.stars!=null&&Regex.IsMatch(data.accent??"","^#[a-fA-F0-9]{6}$"))prefs=data;
        }catch(Exception){Status("偏好文件无法读取，已使用默认设置",true);}
    }
    void WritePrefs(){Atomic(Settings,js.Serialize(prefs));}
    partial void RememberProject(string file){
        prefs.recent.RemoveAll(f=>Same(f,file));prefs.recent.Insert(0,file);
        prefs.recent=prefs.recent.Take(20).ToList();
        try{WritePrefs();}catch(Exception ex){Status("无法更新最近列表  "+ex.Message,true);}
    }
    static string NewProject(string name){
        Directory.CreateDirectory(Projects);
        string result=Path.Combine(Projects,name+".vkstudio");
        for(int n=2;File.Exists(result)||Directory.Exists(result);n++)result=Path.Combine(Projects,name+" ("+n+").vkstudio");
        return result;
    }
    static Theme ReadTheme(string file){
        if(new FileInfo(file).Length>1048576)throw new Exception("主题超过 1 MiB");
        string json=File.ReadAllText(file);
        if(!Project(file))Validate(file,json);
        var t=Parse(json);Validate(file,Flat(t));return t;
    }
    static string CloneProject(string file){
        var t=ReadTheme(file);
        string target=NewProject(Path.GetFileNameWithoutExtension(file)+" 副本");
        Relocate(t,file,target);Atomic(target,js.Serialize(t));return target;
    }
    const long archiveMax=512L*1024*1024;
    static void ExportPack(string file,Theme original,string output){
        if(Same(Local(file,original.external),output))throw new Exception("导出目标不能是数据文件");
        if(!Same(Path.GetExtension(output),".zip"))throw new Exception("请选择 .zip 文件");
        var t=Copy(original);
        string external=Local(file,t.external);
        t.external="";
        var assets=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        MapAssets(t,(raw,bg)=>{
            string full=Local(file,raw);CheckAsset(full,bg);
            if(Same(full,external)||Same(full,output))throw new Exception("外部数据和导出目标不能作为素材");
            if(!assets.ContainsKey(full))assets[full]="assets/"+assets.Count.ToString("D4")+Path.GetExtension(full).ToLowerInvariant();
            return assets[full];
        });
        foreach(var p in t.pages)foreach(var w in p.items)if(w.type!="image")w.file="";
        string json=js.Serialize(t);
        if(Encoding.UTF8.GetByteCount(json)>1048576||assets.Sum(a=>new FileInfo(a.Key).Length)>archiveMax)
            throw new Exception("项目超过 1 MiB 或素材超过 512 MiB");
        string tmp=output+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var zip=ZipFile.Open(tmp,ZipArchiveMode.Create)){
                foreach(var pair in assets)zip.CreateEntryFromFile(pair.Key,pair.Value,CompressionLevel.NoCompression);
                using(var w=new StreamWriter(zip.CreateEntry("project.vkstudio").Open(),new UTF8Encoding(false)))w.Write(json);
            }
            if(File.Exists(output))File.Replace(tmp,output,null);else File.Move(tmp,output);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static void Unpack(ZipArchiveEntry e,Stream dest,long limit){
        if(e.Length>limit)throw new Exception("包内文件过大");
        using(var input=e.Open()){
            byte[] buf=new byte[65536];int n;long size=0;
            while((n=input.Read(buf,0,buf.Length))!=0){
                size+=n;if(size>e.Length||size>limit)throw new Exception("包内文件长度异常");
                dest.Write(buf,0,n);
            }
            if(size!=e.Length)throw new Exception("包内文件不完整");
        }
    }
    static string ImportPack(string input){
        string target=NewProject(Path.GetFileNameWithoutExtension(input));
        string dir=Path.Combine(Projects,"assets-"+Guid.NewGuid().ToString("N"));
        var created=new List<string>();
        try{
            using(var zip=ZipFile.OpenRead(input)){
                if(zip.Entries.Count>2065)throw new Exception("文件数量超限");
                var files=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                long remaining=archiveMax;
                foreach(var entry in zip.Entries){
                    var name=entry.FullName;
                    if(name!="project.vkstudio"&&!Regex.IsMatch(name,@"\Aassets/[0-9]{4}\.(png|jpg|jpeg|bmp|gif|mp4|m4v|mov|mkv|avi|webm)\z"))
                        throw new Exception("不安全或不受支持的包内路径  "+name);
                    if(files.ContainsKey(name))throw new Exception("压缩包中存在重名文件");
                    files.Add(name,entry);
                    if(name!="project.vkstudio"&&(remaining-=entry.Length)<0)throw new Exception("解压上限为 512 MiB");
                }
                Theme t;
                using(var ms=new MemoryStream()){
                    if(!files.ContainsKey("project.vkstudio"))throw new Exception("缺少 Studio 项目");
                    Unpack(files["project.vkstudio"],ms,1048576);
                    t=Parse(new UTF8Encoding(false,true).GetString(ms.ToArray()));
                }
                if(!String.IsNullOrEmpty(t.external))throw new Exception("包中禁止预设外部数据路径");
                foreach(var p in t.pages)foreach(var w in p.items)if(w.type!="image")w.file="";
                MapAssets(t,(raw,bg)=>{
                    if(String.IsNullOrEmpty(raw)||!files.ContainsKey(raw)||raw=="project.vkstudio")throw new Exception("缺失或非法的素材引用");
                    string output=Path.Combine(dir,Path.GetFileName(files[raw].FullName));
                    if(!created.Contains(output)){
                        Directory.CreateDirectory(dir);
                        using(var stream=new FileStream(output,FileMode.CreateNew,FileAccess.Write)){
                            created.Add(output);Unpack(files[raw],stream,archiveMax);
                        }
                    }
                    CheckAsset(output,bg);return Relative(target,output);
                });
                Trial(target,t,Flat(t));Atomic(target,js.Serialize(t));
            }
            return target;
        }catch{
            foreach(var f in created)File.Delete(f);
            if(Directory.Exists(dir)&&!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir);
            throw;
        }
    }
    static BitmapSource Thumbnail(string file){
        var t=ReadTheme(file);t.external="";
        string version=file+File.GetLastWriteTimeUtc(file).Ticks;
        MapAssets(t,(raw,bg)=>{var f=Local(file,raw);version+=f+File.GetLastWriteTimeUtc(f).Ticks;return raw;});
        string cache=Path.Combine(home,"Thumbnails",Hash(version)+".png");
        if(File.Exists(cache)){
            using(var f=File.OpenRead(cache))return BitmapFrame.Create(f,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        }
        var err=new StringBuilder(512);IntPtr engine=vk_open(file,Flat(t),0,err);
        if(engine==IntPtr.Zero)throw new Exception(err.ToString());
        try{
            int index;var image=new WriteableBitmap(480,480,96,96,PixelFormats.Bgr32,null);
            Paint(engine,image,out index);
            var scaled=new TransformedBitmap(image,new ScaleTransform(.35,.35));
            Directory.CreateDirectory(Path.GetDirectoryName(cache));
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(scaled));
            using(var f=File.Create(cache))png.Save(f);
            return scaled;
        }finally{vk_close(engine);}
    }
    void ExportDialog(){
        RequireValid();
        var dlg=new SaveFileDialog{Title="导出布局 · 不含实时外部数据",FileName=Path.GetFileNameWithoutExtension(path),Filter="Studio 主题包（含素材）|*.zip|普通主题 JSON（引用原素材）|*.json"};
        if(dlg.ShowDialog(win)!=true)return;
        SerialPreview(()=>Trial(path,theme,Flat(theme)));
        if(dlg.FilterIndex==2){
            if(!Same(Path.GetExtension(dlg.FileName),".json")||File.Exists(dlg.FileName))
                throw new Exception("为保护已有主题，请使用新的 JSON 文件名");
            var t=Copy(theme);t.external="";Relocate(t,path,dlg.FileName);
            string json=Flat(t);Validate(dlg.FileName,json);
            using(var file=new FileStream(dlg.FileName,FileMode.CreateNew,FileAccess.Write))
            using(var w=new StreamWriter(file,new UTF8Encoding(false)))w.Write(json);
            Status("已导出普通 JSON · 引用原素材，不含外部数据路径");return;
        }
        ExportPack(path,theme,dlg.FileName);
        Status("已导出当前布局与素材 · 外部数据文件和绑定路径已排除");
    }
    Window LibraryWindow(out Func<string> result,out Func<string> action){
        Directory.CreateDirectory(Projects);
        var dlg=new Window{Title="VK Studio  ·  主题库",Owner=win,Width=840,Height=640,MinWidth=590,MinHeight=440,
            MaxHeight=SystemParameters.WorkArea.Height,MaxWidth=SystemParameters.WorkArea.Width,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=BrushOf("#101721"),Foreground=Brushes.White,FontFamily=win.FontFamily,FontSize=13};
        dlg.Resources.MergedDictionaries.Add(win.Resources);
        var panel=new DockPanel{Margin=new Thickness(22)};
        var top=new WrapPanel{Margin=new Thickness(0,0,0,12)};
        var bottom=new WrapPanel{Margin=new Thickness(0,14,0,0)};
        var info=new TextBlock{Foreground=secondary,Margin=new Thickness(0,10,0,0),TextWrapping=TextWrapping.Wrap};
        var list=new ListBox{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        DockPanel.SetDock(top,Dock.Top);DockPanel.SetDock(info,Dock.Bottom);DockPanel.SetDock(bottom,Dock.Bottom);
        panel.Children.Add(top);panel.Children.Add(info);panel.Children.Add(bottom);panel.Children.Add(list);dlg.Content=new Border{Background=dlg.Background,Child=panel};
        string target=null,operation=null,filter="全部";result=()=>target;action=()=>operation;
        Func<string> selectedFile=()=>((FrameworkElement)list.SelectedItem)?.Tag as string;
        Action<string> finish=op=>{
            if(selectedFile()==null)throw new Exception("请先选择一个主题");
            target=selectedFile();operation=op;dlg.DialogResult=true;
        };
        Func<Panel,string,Action,Button> add=(area,label,run)=>{
            var b=new Button{Content=label,Margin=new Thickness(0,0,7,5)};
            b.Click+=(s,e)=>{try{run();}catch(Exception ex){info.Text=ex.Message;}};
            area.Children.Add(b);return b;
        };
        Action refreshList=()=>{
            var prior=selectedFile();list.Items.Clear();
            var all=Builtins.Concat(Directory.GetFiles(Projects,"*.vkstudio")).Concat(prefs.recent).Concat(prefs.stars);
            var files=filter=="收藏"?prefs.stars:filter=="最近"?prefs.recent:filter=="内置"?Builtins:all;
            foreach(var f in files.Distinct(StringComparer.OrdinalIgnoreCase)){
                var row=new DockPanel{Tag=f,Margin=new Thickness(7),ToolTip=f};
                var thumb=new Image{Width=105,Height=105,Margin=new Thickness(0,0,20,0)};
                var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                string name=Path.GetFileNameWithoutExtension(f);
                int i=Array.FindIndex(Builtins,a=>Same(a,f));
                var title=new TextBlock{FontSize=17,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,
                    Text=(prefs.stars.Contains(f)?"★   ":"")+(i<0?name:new[]{"系统监控","光轨","轮播与告警","晴昼"}[i])};
                var subtitle=new TextBlock{Foreground=secondary,Margin=new Thickness(0,7,0,0),Text=i<0?"本地   ·   "+name:"内置   ·   "+name};
                text.Children.Add(title);text.Children.Add(subtitle);row.Children.Add(thumb);row.Children.Add(text);
                // Generate one still per visible card on the UI thread. No decoder pool.
                thumb.IsVisibleChanged+=(s,e)=>{
                    if(!thumb.IsVisible||thumb.Source!=null)return;
                    dlg.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                        if(!dlg.IsVisible||!thumb.IsVisible||thumb.Source!=null)return;
                        try{thumb.Source=Thumbnail(f);}catch(Exception ex){subtitle.Text="预览失败  "+ex.Message;subtitle.ToolTip=ex.Message;}
                    }));
                };
                list.Items.Add(row);if(Same(f,prior))list.SelectedItem=row;
            }
            if(list.Items.Count>0&&list.SelectedItem==null)list.SelectedIndex=0;
            info.Text=list.Items.Count==0?"此分类暂无主题。可在「全部」中添加收藏。":filter+"  ·  "+list.Items.Count+" 个主题。打包不含实时外部数据，导入后需重新绑定。";
            foreach(Button b in top.Children)b.Background=(string)b.Content==filter?BrushOf("#205952"):dark;
        };
        foreach(string name in new[]{"全部","内置","收藏","最近"})add(top,name,()=>{filter=name;refreshList();});
        add(top,"导入主题包",()=>{
            var open=new OpenFileDialog{Filter="Studio 主题包|*.zip",Title="仅导入可信来源的主题包"};
            if(open.ShowDialog(dlg)!=true)return;
            string f=ImportPack(open.FileName);Remember(f);filter="最近";refreshList();list.SelectedIndex=0;
            info.Text="已导入独立副本，实时外部数据须重新选择。";
        });
        add(top,"导出当前草稿",()=>{operation="导出";dlg.DialogResult=true;});
        add(top,"恢复默认副本",()=>{target=DefaultFile();operation="复制编辑";dlg.DialogResult=true;});
        var apply=add(bottom,"应用到屏幕",()=>finish("应用"));
        apply.Background=mint;apply.Foreground=dark;
        add(bottom,"打开编辑",()=>finish("打开"));add(bottom,"复制编辑",()=>finish("复制编辑"));
        add(bottom,"收藏 / 取消收藏",()=>{
            string f=selectedFile();if(f==null)return;
            if(!prefs.stars.Remove(f))prefs.stars.Add(f);WritePrefs();refreshList();
        });
        add(bottom,"返回",()=>dlg.Close());
        list.MouseDoubleClick+=(s,e)=>{if(selectedFile()!=null)finish("打开");};
        refreshList();return dlg;
    }
    void Library(){
        sync.Stop();Suspend();refresh.Stop();
        try{
            Func<string> target,op;var dialog=LibraryWindow(out target,out op);
            if(dialog.ShowDialog()!=true)return;
            if(op()=="导出"){ExportDialog();return;}
            if(!Leave())return;
            string file=target();
            if(op()=="复制编辑")file=CloneProject(file);
            Load(file);
            if(op()=="应用")Apply();
        }finally{if(ctx==IntPtr.Zero&&!closed)Reload();}
    }
}
