using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.IO;
using System.Text.RegularExpressions;

partial class Studio {
    readonly DispatcherTimer measurement=new DispatcherTimer{Interval=TimeSpan.FromSeconds(8)};
    string cost;
    string Estimate(int i){
        var p=theme.pages[i];
        if(Video(p.background))return (Path.GetExtension(p.background).ToLowerInvariant()==".gif"?"GIF":"视频")+" · "+p.fps+" fps · 解码开销较高";
        if(p.animation!="")return "程序动画 · "+p.fps+" fps · 随帧率增加";
        bool dynamic=p.items.Any(w=>w.visible&&(w.key!=""||w.text.Contains("{")));
        return dynamic?"监控 · 1 Hz · 低":theme.pages.Count>1?"轮播图 · 1 Hz · 低":"静态壁纸 · 2 秒保活 · 最低";
    }
    void ShowCost(int i){
        string next=Estimate(i);
        if(cost==next)return;
        cost=next;var label=Find<TextBlock>("Cost");
        label.Text="估算   "+next;
        label.ToolTip="按当前页的刷新和解码方式估算。素材分辨率和指标种类会影响开销。点击「实测」采样当前显示与测温进程，不含预览或 FFmpeg。";
    }
    class Counter {
        public string name;
        public long cpu,tick,bytes;
    }
    static Dictionary<uint,Counter> Counters(){
        var result=new Dictionary<uint,Counter>();
        using(var q=new ManagementObjectSearcher("SELECT IDProcess, Name, PercentProcessorTime, Timestamp_Sys100NS, WorkingSetPrivate FROM Win32_PerfRawData_PerfProc_Process WHERE Name='vk-lcd' OR Name='vk-cpu'"))
        using(var rows=q.Get())foreach(ManagementObject row in rows)
            result[(uint)row["IDProcess"]]=new Counter{name=(string)row["Name"],cpu=Convert.ToInt64(row["PercentProcessorTime"]),
                tick=Convert.ToInt64(row["Timestamp_Sys100NS"]),bytes=Convert.ToInt64(row["WorkingSetPrivate"])};
        return result;
    }
    Dictionary<uint,Counter> baseline;
    void BeginMeasure(){
        baseline=Counters();if(!baseline.Any())throw new Exception("未发现显示或测温进程");
        Find<Button>("Measure").IsEnabled=false;measurement.Start();Status("实测进行中 · 约 8 秒，仅统计显示与测温进程");
    }
    void EndMeasure(){
        measurement.Stop();Find<Button>("Measure").IsEnabled=true;
        var end=Counters();double ms=0;
        if(end.Count!=baseline.Count)throw new Exception("进程变化，请重测");
        foreach(var pair in end){
            if(!baseline.TryGetValue(pair.Key,out var a)||pair.Value.tick<=a.tick)throw new Exception("样本不足，请重测");
            ms+=1000.0*(pair.Value.cpu-a.cpu)/(pair.Value.tick-a.tick);
        }
        Status($"实测 {String.Join(" + ",end.Values.Select(v=>v.name))}   ·   CPU {ms:F2} ms/s   ·   末次私有工作集 {end.Values.Sum(v=>v.bytes)/1048576.0:F2} MiB   ·   不含解码");
    }
    void Accent(){
        mint=BrushOf(prefs.accent);win.Resources["accent"]=mint;
        if(theme!=null)Populate();
    }
    void Options(){
        var menu=new ContextMenu{PlacementTarget=Find<Button>("Options")};
        StartupMenu(menu);
        foreach(var pair in new Dictionary<string,string>{{"薄荷绿","#57E4C7"},{"冰蓝","#88CCFF"},{"浅紫","#C7ADFF"},{"琥珀","#FFD290"}}){
            var m=new MenuItem{Header=pair.Key,IsChecked=prefs.accent==pair.Value};
            m.Click+=(s,e)=>Safe(()=>{prefs.accent=pair.Value;Accent();WritePrefs();});
            menu.Items.Add(m);
        }
        menu.Items.Add(new Separator());
        var effects=new MenuItem{Header="交互动效",IsCheckable=true,IsChecked=prefs.effects};
        effects.Click+=(s,e)=>Safe(()=>{prefs.effects=effects.IsChecked;WritePrefs();});
        menu.Items.Add(effects);menu.IsOpen=true;
    }
    void Pulse(FrameworkElement element){
        if(!prefs.effects||!win.IsVisible||!SystemParameters.ClientAreaAnimation)return;
        element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.65,1,TimeSpan.FromMilliseconds(120)){FillBehavior=FillBehavior.Stop});
    }
    void Disabled(string name,string help){
        var button=Find<Button>(name);
        ToolTipService.SetShowOnDisabled(button,true);
        button.ToolTip=help;
    }
    void Layout(){
        bool narrow=win.ActualWidth>0&&win.ActualWidth<1070;
        var area=Find<Grid>("Area");
        area.ColumnDefinitions[0].Width=new GridLength(narrow?214:245);
        area.ColumnDefinitions[2].Width=new GridLength(narrow?271:308);
        Find<FrameworkElement>("Center").Margin=new Thickness(narrow?7:18,6,narrow?7:18,6);
        Find<FrameworkElement>("Model").Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        Find<FrameworkElement>("FileTitle").Visibility=Visibility.Visible;
        foreach(string name in new[]{"New","Open","SaveAs","Undo","Redo","Save","Options","Start","Library"})
            Find<Button>(name).Padding=narrow?new Thickness(6,7,6,7):new Thickness(name=="Start"?16:10,7,name=="Start"?16:10,7);
        Find<TextBlock>("Logo").FontSize=narrow?17:21;
        Find<TextBlock>("Logo").Margin=new Thickness(0,0,narrow?8:21,0);
        Find<FrameworkElement>("PageButtons").Margin=new Thickness(0,4,0,8);
    }
    bool NeedsFrames()=>cycling&&theme.pages.Count>1||Video(Page.background)||Page.animation!=""||
        Page.items.Any(w=>w.visible&&(w.text.Contains("{")||w.key!=""));
    void Appearance(){
        var area=SystemParameters.WorkArea;
        win.Width=Math.Min(win.Width,area.Width);win.Height=Math.Min(win.Height,area.Height);
        win.SizeChanged+=(s,e)=>Layout();
        win.StateChanged+=(s,e)=>{
            if(win.WindowState==WindowState.Minimized)Suspend();
            else if(ctx==IntPtr.Zero)Safe(()=>Reload());
        };
        On("Options",Options);On("Measure",BeginMeasure);
        measurement.Tick+=(s,e)=>Safe(EndMeasure);
        Disabled("Undo","Ctrl + Z · 有编辑记录时可撤销");Disabled("Redo","Ctrl + Y · 撤销过的操作可重做");
        Disabled("Group","Ctrl + G · 选择两个或更多未锁定图层");
        Disabled("Ungroup","Ctrl + Shift + G · 选择未锁定的组合");
        Disabled("DelPage","至少保留一张普通页面");Disabled("ItemTab","请先选择图层");
        Disabled("Up","选择未锁定且未置顶的图层");Disabled("Down","选择未锁定且未置底的图层");
        Disabled("Duplicate","Ctrl + D · 选择可编辑图层");Disabled("Remove","Delete · 选择可编辑图层");
        Disabled("Measure","仅按需测量 8 秒 · 不含 FFmpeg、Studio 和驱动");
        Disabled("Options","开机自启、Studio 配色与动画偏好");
        Disabled("Start","Ctrl + Enter · 校验全部页面并应用到显示入口");
        Layout();Accent();
    }
}

