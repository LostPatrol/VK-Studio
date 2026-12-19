using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;
using Microsoft.Win32;
using Shape=System.Windows.Shapes.Rectangle;

public class Widget {
    public string type="text", text="", key="", color="#F5F8FF", track="#29323E", alert="#FF5942";
    public string align="left", font="Segoe UI", file="";
    public int x=0,y=0,w=-1,h=-1,size=24,weight=600,decimals=0,thickness=4,fillOpacity=0;
    public double min=0,max=100,warn=1e9;
    public bool visible=true,gradient=false,locked=false;
    public string label="",group="";
}
public class PageSpec {
    public string name="Display", color="#0B1018", background="",fit="cover",animation="",when="";
    public int fps=10,seconds=12;
    public double above=80;
    public List<Widget> items=new List<Widget>();
}
public class Theme {
    public string external="";
    public int ttl=10;
    public List<PageSpec> pages=new List<PageSpec>();
}
partial class Studio {
    [DllImport("vk-render.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern IntPtr vk_open(string file,string text,int page,StringBuilder error);
    [DllImport("vk-render.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int vk_draw(IntPtr ctx,out IntPtr pixels,out int page,StringBuilder error);
    [DllImport("vk-render.dll",ExactSpelling=true)]
    static extern void vk_close(IntPtr ctx);
    [DllImport("vk-render.dll",ExactSpelling=true)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool vk_move(IntPtr ctx,int page,int layer,int x,int y,int w,int h);

    static readonly JavaScriptSerializer js=new JavaScriptSerializer{ MaxJsonLength=1048576 };
    static readonly string bin=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string folder=Path.GetFullPath(Path.Combine(bin,@"..\themes"));
    static readonly string[] keys={"","cpu.temp","cpu.load","gpu.temp","gpu.load","ram.load","ram.used","ram.total","vram.load","vram.used","vram.total","cpu.power","gpu.power","ext.value"};
    static readonly string[] kinds={"text","bar","ring","graph","rect","image"};
    static readonly string[] labels={"文字","进度条","圆环","曲线","色块","图片"};
    static readonly string[] metrics={"不绑定","CPU 温度","CPU 占用率","GPU 温度","GPU 占用率","内存占用率","已用内存 GiB","总内存 GiB","显存占用率","已用显存 GiB","总显存 GiB","CPU 功耗","GPU 功耗","外部数值"};
    static Brush mint=BrushOf("#57E4C7"), secondary=BrushOf("#A9B9CE"), dark=BrushOf("#283244");
    static Brush BrushOf(string hex){return (Brush)new BrushConverter().ConvertFromString(hex);}
    readonly Window win;
    readonly ListBox layers,pages;
    readonly StackPanel fields;
    readonly Grid board;
    readonly WriteableBitmap raster=new WriteableBitmap(480,480,96,96,PixelFormats.Bgr32,null);
    readonly DispatcherTimer timer=new DispatcherTimer();
    readonly DispatcherTimer refresh=new DispatcherTimer();
    readonly Stack<string> undo=new Stack<string>(),redo=new Stack<string>();
    Theme theme;
    string path,saved;
    int page,selected=-1;
    bool pageTab=true,listing,cycling,dragging,resizing;
    Point origin;
    IntPtr ctx;
    bool hasMovie,discardOnClose;
    PageSpec Page {get{return theme.pages[page];}}
    Widget W {get{return selected<0?null:Page.items[selected];}}
    T Find<T>(string name) where T:FrameworkElement {return (T)win.FindName(name);}
    void On(string name,Action a){Find<Button>(name).Click+=(s,e)=>Safe(a);}
    void Safe(Action a){try{a();}catch(Exception ex){Status(ex.GetBaseException().Message,true);}}
    void Status(string text,bool bad=false){
        var t=Find<TextBlock>("Status");Pulse(t); t.Text=text;t.ToolTip=text;t.Foreground=bad?BrushOf("#FFA681"):secondary;
    }
    // Reflection enumeration order can change after a field lookup on .NET Framework.
    // Snapshot in declaration order so a property panel cannot dirty or republish a file.
    static readonly Dictionary<Type,System.Reflection.FieldInfo[]> schema=new[]{typeof(Theme),typeof(PageSpec),typeof(Widget)}
        .ToDictionary(t=>t,t=>t.GetFields().OrderBy(f=>f.MetadataToken).ToArray());
    static object FieldsOf(object value,bool flat){
        var fields=new Dictionary<string,object>();
        foreach(var field in schema[value.GetType()]){
            object v=field.GetValue(value);
            if(field.Name=="gradient"&&!(bool)v)continue;
            if(field.Name=="fillOpacity"&&(int)v==0)continue;
            if(flat&&value is Widget w&&(field.Name=="locked"||field.Name=="group"||field.Name=="label"||field.Name=="warn"&&w.warn==1e9))continue;
            if(v is List<PageSpec> ps)v=ps.Select(p=>FieldsOf(p,flat)).ToArray();
            if(v is List<Widget> ws)v=ws.Select(item=>FieldsOf(item,flat)).ToArray();
            fields.Add(field.Name,v);
        }
        return fields;
    }
    string Json(){return js.Serialize(FieldsOf(theme,false));}
    static T Copy<T>(T o){return js.Deserialize<T>(js.Serialize(o));}
    static string DefaultFile(){return Path.Combine(folder,"dashboard.json");}
    bool Dirty(){return Json()!=saved;}
    void Title(){
        string title=(Dirty()?"未保存 · ":Project(path)?"已保存 · ":"源文件 · ")+Path.GetFileName(path);
        Find<TextBlock>("FileTitle").Text=title;Find<TextBlock>("FileTitle").ToolTip=path;
        win.Title=title+"   ·   VK Studio";
        Find<Button>("Undo").IsEnabled=undo.Count>0;
        Find<Button>("Redo").IsEnabled=redo.Count>0;
    }
    bool Leave(){
        if(!Dirty()&&invalid.Count==0)return true;
        sync.Stop();
        var a=isolated&&discardOnClose?MessageBoxResult.No:MessageBox.Show(win,"保存当前主题的修改吗？","VK Studio",MessageBoxButton.YesNoCancel);
        return a==MessageBoxResult.No || (a==MessageBoxResult.Yes && Save(false));
    }
    void Queue(){
        refresh.Stop();refresh.Start();Title();
    }
    void Schedule(){
        sync.Stop();if(Find<CheckBox>("Sync").IsChecked==true)sync.Start();
    }
    void Changed(string before,bool rebuild=true){
        if(before==Json())return;
        undo.Push(before);redo.Clear();Queue();Schedule();
        if(rebuild) Populate();
        else {List();Outline();}
    }
    void Travel(Stack<string> from,Stack<string> to){
        if(from.Count==0)return;
        to.Push(Json());theme=js.Deserialize<Theme>(from.Pop());
        page=Math.Min(page,theme.pages.Count-1);
        Select(Math.Min(selected,Page.items.Count-1));Queue();Schedule();
    }
    static string Local(string baseFile,string file){
        if(string.IsNullOrEmpty(file))return "";
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(baseFile),file));
    }
    static string Relative(string baseFile,string file){
        if(string.IsNullOrEmpty(file))return "";
        Uri root=new Uri(Path.GetDirectoryName(baseFile)+Path.DirectorySeparatorChar);
        var u=root.MakeRelativeUri(new Uri(Path.GetFullPath(file)));
        return u.IsAbsoluteUri?file:Uri.UnescapeDataString(u.ToString());
    }
    static void Relocate(Theme t,string oldPath,string newPath){
        Func<string,string> fix=s=>Relative(newPath,Local(oldPath,s));
        t.external=fix(t.external);
        foreach(var p in t.pages){p.background=fix(p.background);foreach(var w in p.items)w.file=fix(w.file);}
    }
    void Load(string file){
        if(new FileInfo(file).Length>1048576)throw new Exception("主题超过 1 MiB");
        var json=File.ReadAllText(file,Encoding.UTF8);
        var t=Parse(json);
        if(!Project(file))Validate(file,json);
        Validate(file,Flat(t));
        Remember(file);
        path=file;theme=t;Reset(true);
    }
    void Reset(bool fromDisk){
        sync.Stop();Find<CheckBox>("Sync").IsChecked=false;
        saved=fromDisk?Json():"";undo.Clear();redo.Clear();page=0;chosen.Clear();selected=-1;pageTab=true;cycling=false;
        Populate();Reload();Title();
    }
    void Open(){
        if(!Leave())return;
        var d=new OpenFileDialog{Title="打开主题",InitialDirectory=Path.GetDirectoryName(path),Filter="Studio 草稿与主题|*.vkstudio;*.json"};
        if(d.ShowDialog(win)==true)Load(d.FileName);
    }
    void New(){
        if(!Leave())return;
        theme=new Theme();theme.pages.Add(new PageSpec{name="新页面"});
        Page.items.Add(new Widget{w=480,text="{time}",align="center",size=42,h=72,y=204});
        path=Path.Combine(Projects,"未命名.vkstudio");Reset(false);
    }
    static void Validate(string file,string json){
        var err=new StringBuilder(512);
        var candidate=vk_open(file,json,-1,err);
        if(candidate==IntPtr.Zero)throw new Exception(err.ToString());
        vk_close(candidate);
    }
    static int Paint(IntPtr engine,WriteableBitmap target,out int index){
        var err=new StringBuilder(512); IntPtr pixels;
        int delay=vk_draw(engine,out pixels,out index,err);
        if(delay<0)throw new Exception(err.ToString());
        target.WritePixels(new Int32Rect(0,0,480,480),pixels,480*480*4,480*4);
        return delay;
    }
    void Rate(int ms,int index){
        ShowCost(index);
        if(timer.Interval.TotalMilliseconds!=ms)timer.Interval=TimeSpan.FromMilliseconds(ms);
        Find<TextBlock>("Rate").Text=theme.pages[index].name+"    ·    "+(1000.0/ms).ToString("0.#")+" Hz";
    }
    bool Reload(){
        refresh.Stop();
        if(hasMovie)Suspend();
        var err=new StringBuilder(512);
        IntPtr next=vk_open(path,Flat(theme),cycling?-1:page,err);
        if(next==IntPtr.Zero){Status("保留上次预览   "+err,true);return false;}
        try{
            int index;int ms=Paint(next,raster,out index);
            timer.Stop();if(ctx!=IntPtr.Zero)vk_close(ctx);
            ctx=next;next=IntPtr.Zero;hasMovie=theme.pages.Any(p=>Video(p.background));
            Rate(ms,index);Sample();if(NeedsFrames()&&win.WindowState!=WindowState.Minimized)timer.Start();
            if(cycling)Status("轮播与阈值预览，选择页面可退出");
            return true;
        }catch(Exception ex){Status(ex.Message,true);return false;}
        finally{if(next!=IntPtr.Zero)vk_close(next);}
    }
    void Tick(){
        try{
            int index;int step=Paint(ctx,raster,out index);
            if(index>=0 && index<theme.pages.Count)Rate(step,index);Sample();
        }catch(Exception e){timer.Stop();Status(e.Message,true);}
    }
    void List(){
        listing=true;
        int previous=layers.SelectedIndex;
        pages.Items.Clear();
        for(int i=0;i<theme.pages.Count;i++)pages.Items.Add((i+1).ToString("00")+"   "+theme.pages[i].name+(theme.pages[i].when!=""?"  ◆":""));
        pages.SelectedIndex=page;
        layers.Items.Clear();
        for(int i=Page.items.Count-1;i>=0;i--){
            var row=LayerRow(Page.items[i]);layers.Items.Add(row);
            if(chosen.Contains(Page.items[i]))layers.SelectedItems.Add(row);
        }
        if(layers.SelectedIndex>=0 && layers.SelectedIndex!=previous)layers.ScrollIntoView(layers.SelectedItem);
        listing=false;LayerState();Find<TextBlock>("Empty").Visibility=Page.items.Count==0?Visibility.Visible:Visibility.Collapsed;
        Find<Button>("DelPage").IsEnabled=theme.pages.Count>1&&theme.pages.Any(p=>p!=Page&&p.when=="");
        Find<Button>("Auto").Content=cycling?"结束轮播":"预览轮播";
    }
    void Populate(){List();Properties();Outline();}
    void ChangePage(int i){
        page=i;chosen.Clear();selected=-1;pageTab=true;cycling=false;
        Populate();Queue();
    }
    void AddPage(bool clone){
        if(theme.pages.Count>=16)throw new Exception("每个主题最多 16 页");
        var before=Json();var p=clone?Copy(Page):new PageSpec();
        if(clone)p.name+=" 副本";
        theme.pages.Add(p);ChangePage(theme.pages.Count-1);Changed(before);
    }
    void DeletePage(){
        if(theme.pages.Count<=1||!theme.pages.Any(p=>p!=Page&&p.when==""))return;
        var before=Json();theme.pages.RemoveAt(page);ChangePage(Math.Max(0,page-1));Changed(before);
    }
    void Add(string kind){
        if(Page.items.Count>=128)return;
        var w=new Widget{type=kind,x=100,y=200,w=280,h=52,size=28};
        if(kind=="text")w.text="自定义文字";
        if(kind=="bar"||kind=="ring"||kind=="graph"){
            w.key="cpu.load";w.color="#48E4CF";
            if(kind=="bar")w.h=12;
            if(kind=="ring"){w.w=w.h=140;w.x=w.y=170;w.thickness=9;}
            if(kind=="graph")w.h=96;
        }
        if(kind=="image"){
            string f=Pick("图片|*.jpg;*.jpeg;*.png;*.bmp");
            if(f!=null)InsertFile(Local(path,f),false,new Point(240,240));return;
        }
        var before=Json();Page.items.Add(w);Select(Page.items.Count-1);Changed(before);
    }
    DockPanel Row(string name){
        var r=new DockPanel{Margin=new Thickness(0,0,0,7)};
        r.Children.Add(new TextBlock{Text=name,Width=76,Foreground=secondary,VerticalAlignment=VerticalAlignment.Center});
        section.Children.Add(r);return r;
    }
    string Pick(string filter){
        var d=new OpenFileDialog{Filter=filter,InitialDirectory=Path.GetDirectoryName(path)};
        return d.ShowDialog(win)==true?Relative(path,d.FileName):null;
    }
    void Field(object source,string key,string caption,string filter=null,bool color=false){
        var field=source.GetType().GetField(key);
        var line=Row(caption);
        var t=new TextBox{Text=Convert.ToString(field.GetValue(source),CultureInfo.InvariantCulture)};
        Func<string> current=()=>key=="warn"&&(double)field.GetValue(source)==1e9?"":Convert.ToString(field.GetValue(source),CultureInfo.InvariantCulture);
        t.Text=current();
        var hint=Hint();
        Action commit=()=>{
            try{
                if(t.Text!=current()){
                    var v=key=="warn"&&t.Text==""?(object)1e9:Convert.ChangeType(t.Text,field.FieldType,CultureInfo.InvariantCulture);
                    if(color&&!System.Text.RegularExpressions.Regex.IsMatch(t.Text,"^#[A-Fa-f0-9]{6}$"))throw new Exception("请输入 #RRGGBB 颜色");
                    SetValue(source,key,v);
                    if(color&&line.Children.Count>1)((Button)line.Children[1]).Background=BrushOf(t.Text);
                }
                Invalid(t,hint,null);
            }catch(Exception ex){Invalid(t,hint,caption+" · "+ex.Message);}
        };
        t.Tag=commit;t.LostKeyboardFocus+=(s,e)=>commit();
        t.KeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){t.Text=current();Invalid(t,hint,null);e.Handled=true;}
            if(e.Key==Key.Enter){commit();e.Handled=true;}
        };
        if(filter!=null || color){
            var b=new Button{Content="…",Padding=new Thickness(9,3,9,3),Margin=new Thickness(5,0,0,0)};
            if(color)try{b.Background=BrushOf(t.Text);}catch{}
            b.Click+=(s,e)=>Safe(()=>{
                if(color){
                    using(var dlg=new System.Windows.Forms.ColorDialog()){
                        dlg.FullOpen=true;
                        try{dlg.Color=System.Drawing.ColorTranslator.FromHtml(t.Text);}catch{}
                        if(dlg.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
                        t.Text=String.Format("#{0:X2}{1:X2}{2:X2}",dlg.Color.R,dlg.Color.G,dlg.Color.B);
                        b.Background=BrushOf(t.Text);
                    }
                }else{var file=Pick(filter);if(file==null)return;t.Text=file;}
                commit();
            });
            DockPanel.SetDock(b,Dock.Right);line.Children.Add(b);
        }
        line.Children.Add(t);
    }
    void Choice(object source,string key,string caption,string[] values,string[] names,bool custom=false){
        var field=source.GetType().GetField(key);
        var val=(string)field.GetValue(source);
        if(Array.IndexOf(values,val)<0){values=values.Concat(new[]{val}).ToArray();names=names.Concat(new[]{val}).ToArray();}
        var c=new ComboBox{ItemsSource=names,MinHeight=29,SelectedIndex=Array.IndexOf(values,val)};
        c.SelectionChanged+=(s,e)=>{
            if(c.SelectedIndex<0)return;
            try{SetValue(source,key,values[c.SelectedIndex]);}
            catch(Exception ex){c.SelectedIndex=Array.IndexOf(values,(string)field.GetValue(source));Status(ex.Message,true);}
        };
        Row(caption).Children.Add(c);
    }
    void Help(string s){
        section.Children.Add(new TextBlock{Text=s,TextWrapping=TextWrapping.Wrap,Foreground=secondary,FontSize=12,Margin=new Thickness(0,2,0,7)});
    }
    void Properties(){
        fields.Children.Clear();section=fields;sample=null;invalid.Clear();
        bool edit=!pageTab && W!=null;
        Find<Button>("ItemTab").IsEnabled=W!=null;
        foreach(string name in new[]{"ItemTab","PageTab"}){
            bool active=(name=="ItemTab")==edit;
            var b=Find<Button>(name);b.Background=active?mint:dark;b.Foreground=active?dark:Brushes.White;
        }
        if(!edit){PageFields();return;}
        if(!Editable||chosen.Count>1){Help(Editable?"多选图层 · 拖动或缩放选框，使用左侧对齐与分布工具。":"已锁定 · 在图层列表解锁后修改。");return;}
        ComponentFields(W);
    }
    static int Clamp(int a,int b){return Math.Max(0,Math.Min(a,b));}
    static Process StartTool(string tool,string args,bool elevate=false){
        return Process.Start(new ProcessStartInfo(Path.Combine(bin,tool+".exe"),args){
            UseShellExecute=elevate,Verb=elevate?"runas":"",WorkingDirectory=bin,
            WindowStyle=ProcessWindowStyle.Hidden,CreateNoWindow=true
        });
    }
    Studio(string file){
        using(var stream=typeof(Studio).Assembly.GetManifestResourceStream("Studio.xaml"))win=(Window)XamlReader.Load(stream);
        fields=Find<StackPanel>("Fields");board=Find<Grid>("Board");layers=Find<ListBox>("Layers");pages=Find<ListBox>("Pages");
        Find<Image>("Preview").Source=raster;
        timer.Tick+=(s,e)=>Tick();refresh.Interval=TimeSpan.FromMilliseconds(130);refresh.Tick+=(s,e)=>{refresh.Stop();Safe(()=>Reload());};
        pages.SelectionChanged+=(s,e)=>{if(!listing && pages.SelectedIndex>=0)ChangePage(pages.SelectedIndex);};
        SetupLayers();
        board.MouseLeftButtonDown+=Press;board.MouseMove+=Drag;board.MouseLeftButtonUp+=(s,e)=>Release();
        board.LostMouseCapture+=(s,e)=>Release();win.PreviewKeyDown+=KeyPress;
        On("New",New);On("Open",Open);On("Save",()=>Save(false));On("SaveAs",()=>Save(true));
        On("Undo",()=>Travel(undo,redo));On("Redo",()=>Travel(redo,undo));
        ReadPrefs();Appearance();On("Library",Library);
        SetupPublish();
        On("AddPage",()=>AddPage(false));On("ClonePage",()=>AddPage(true));On("DelPage",DeletePage);
        On("Up",()=>Modify("上移"));On("Down",()=>Modify("下移"));On("Remove",()=>Modify("删除"));On("Duplicate",()=>Modify("复制"));
        On("ItemTab",()=>Select(selected));On("PageTab",()=>{pageTab=true;Properties();Outline();});
        On("Auto",()=>{cycling=!cycling;Populate();Reload();});
        On("Add",Components);
        win.Closing+=(s,e)=>{try{
            if(Keyboard.FocusedElement is TextBox input && input.Tag is Action commit)commit();
            sync.Stop();e.Cancel=!Leave();
        }catch(Exception ex){if(isolated)File.WriteAllText(Path.Combine(home,"closing.txt"),ex.ToString());Status(ex.Message,true);e.Cancel=true;}};
        win.Closed+=(s,e)=>Dispose();
        Load(file);Status("本地预览   ·   保存草稿不会改变当前显示");
    }
    void Dispose(){closed=true;measurement.Stop();sync.Stop();refresh.Stop();Suspend();}
    void Test(string folderPath){
        try{
            if(ctx==IntPtr.Zero)throw new Exception("No preview");
            var original=Json();
            layers.SelectedIndex=0;
            if(W==null || pageTab)throw new Exception("Layer selection failed");
            Add("ring");var before=Json();BeginMove(false);Transform(39-W.x,60-W.y,false);BeginMove(true);Transform(77-W.w,88-W.h,false);Changed(before);
            if(W.x!=39 || W.h!=88 || !Reload())throw new Exception("Move/resize failed");
            Travel(undo,redo);Travel(undo,redo);
            if(Json()!=original)throw new Exception("Undo failed");
            Travel(redo,undo);Modify("复制");Modify("下移");Modify("删除");AddPage(true);DeletePage();
            if(!Reload() || !vk_move(ctx,page,Page.items.Count-1,50,50,200,200))throw new Exception("Drag failed");
            Select(Page.items.Count-1);Modify("删除");
            if(!Reload())throw new Exception("Page edit failed");
            path=Path.Combine(folderPath,"editor-test.vkstudio");saved="test";
            if(!Save(false))throw new Exception("Save failed");
            Load(path);Select(-1);
            if(!Publish()||Publish())throw new Exception("发布去重失败");
            string held=File.ReadAllText(Entry);
            Page.color="error";bool failed=false;
            try{Publish();}catch{failed=true;}
            if(!failed||held!=File.ReadAllText(Entry))throw new Exception("发布回退失败");
            Load(path);Select(-1);
            if(held.Contains("locked")||held.Contains("label")||held.Contains("group"))throw new Exception("元数据泄漏");
            TestStages(folderPath);
            System.Threading.Thread.Sleep(1020);Tick();
            win.Width=1196;win.Height=802;
            var content=(FrameworkElement)win.Content;var size=new Size(1180,762);
            content.Measure(size);content.Arrange(new Rect(size));content.UpdateLayout();
            var snap=new RenderTargetBitmap(1180,762,96,96,PixelFormats.Pbgra32);
            snap.Render(content);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(snap));
            using(var f=File.Create(Path.Combine(folderPath,"editor.png")))png.Save(f);
        }finally{Dispose();}
    }
    partial void TestStages(string dir);
    [STAThread] public static int Main(string[] args){
        if(args.Length>0&&args[0].StartsWith("--startup-",StringComparison.Ordinal))return StartupCommand(args);
        bool test=args.Length==2 && args[0]=="--test";
        try{
            if(args.Length==3&&args[0]=="--lifecycle")return LifeTest(args[1],args[2]);
            if(test){isolated=true;home=Path.GetFullPath(args[1]);}
            var app=new Application();var editor=new Studio(!test && args.Length>0?Path.GetFullPath(args[0]):DefaultFile());
            if(test){editor.Test(Path.GetFullPath(args[1]));return 0;}
            app.Run(editor.win);return 0;
        }catch(Exception e){
            if(test)File.WriteAllText(Path.Combine(args[1],"editor-error.txt"),e.ToString());
            else MessageBox.Show(e.GetBaseException().Message,"VK Studio");
            return 1;
        }
    }
}



