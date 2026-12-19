using System;
using System.Linq;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Threading;

partial class Studio {
    StackPanel section;
    readonly Dictionary<string,bool> expanded=new Dictionary<string,bool>();
    readonly HashSet<TextBox> invalid=new HashSet<TextBox>();
    TextBlock sample;
    [DllImport("vk-render.dll",ExactSpelling=true)]
    static extern void vk_values(IntPtr ctx,[Out] double[] values);

    [DllImport("vk-render.dll",ExactSpelling=true)]
    static extern void vk_vram(IntPtr ctx,[Out] double[] values);
    [DllImport("vk-render.dll",ExactSpelling=true)]
    static extern void vk_power(IntPtr ctx,[Out] double[] values);
    void Heading(string title,bool open=true){
        section=new StackPanel{Margin=new Thickness(0,8,0,4)};
        var exp=new Expander{Foreground=mint,Header=title,Content=section,Margin=new Thickness(0,7,0,6),
            IsExpanded=expanded.ContainsKey(title)?expanded[title]:open};
        exp.Expanded+=(s,e)=>expanded[title]=true;
        exp.Collapsed+=(s,e)=>expanded[title]=false;
        fields.Children.Add(exp);
    }
    void RequireValid(){
        if(invalid.Count!=0)throw new Exception("请修正红色标记的字段，按 Esc 可恢复原值");
    }
    void Invalid(TextBox t,TextBlock hint,string error){
        if(error==null){invalid.Remove(t);t.ClearValue(Control.BorderBrushProperty);hint.Visibility=Visibility.Collapsed;}
        else{
            invalid.Add(t);sync.Stop();t.BorderBrush=BrushOf("#FF8F78");hint.Text=error;
            hint.Visibility=Visibility.Visible;Status("输入未提交 · "+error,true);
        }
    }
    TextBlock Hint(){
        var hint=new TextBlock{Foreground=BrushOf("#FFAD91"),FontSize=12,TextWrapping=TextWrapping.Wrap,
            Margin=new Thickness(0,0,0,8),Visibility=Visibility.Collapsed};
        section.Children.Add(hint);return hint;
    }
    static bool Metric(string key)=>keys.Contains(key)||(key.StartsWith("ext.")&&key.Length>4&&key.IndexOfAny(new[]{'{','}'})<0);
    static void VerifyTemplate(string text){
        if(Regex.IsMatch(Regex.Replace(text,@"\{[^{}]+\}",""),@"[{}]"))throw new Exception("模板花括号不完整");
        foreach(Match m in Regex.Matches(text,@"\{([^{}]+)\}")){
            string k=m.Groups[1].Value;
            if(!Metric(k)&&!new[]{"value","time","date","hhmm","cpu.name","gpu.name"}.Contains(k))throw new Exception("未知模板字段  "+k);
        }
    }
    void SetValue(object obj,string key,object value){
        var field=obj.GetType().GetField(key);var old=field.GetValue(obj);
        if(Object.Equals(old,value))return;
        var before=Json();
        if(value is string str){
            if(str.Contains("\0"))throw new Exception("字段包含无效字符");
            if(key=="text")VerifyTemplate(str);
            if(key=="key"||key=="when")if(!Metric(str))throw new Exception("外部字段请使用 ext.字段名");
            if(key=="external"&&str!=""&&!String.Equals(Path.GetExtension(str),".json",StringComparison.OrdinalIgnoreCase))
                throw new Exception("请指定 JSON 数据文件");
            if(key=="file"||key=="background"&&str!="")CheckAsset(Local(path,str),key=="background");
        }
        if(value is double d&&(Double.IsNaN(d)||Double.IsInfinity(d)))throw new Exception("请输入有限数值");
        field.SetValue(obj,value);
        try{
            if(obj is Widget w){
                if(w.x<0||w.y<0||w.w<1||w.h<1||(long)w.x+w.w>480||(long)w.y+w.h>480)
                    throw new Exception("位置与尺寸须在 480 × 480 以内");
                if(w.size<6||w.size>300)throw new Exception("字号范围 6–300");
                if(w.weight<100||w.weight>900)throw new Exception("字重范围 100–900");
                if(w.decimals<0||w.decimals>3)throw new Exception("小数位范围 0–3");
                if(w.fillOpacity<0||w.fillOpacity>100)throw new Exception("填充不透明度范围 0–100%");
                if(w.thickness<1||w.thickness>100)throw new Exception("线宽范围 1–100");
                if(w.min>=w.max)throw new Exception("下限必须小于上限");
                if(key=="warn"&&w.warn!=1e9&&Math.Abs(w.warn)>1000000)throw new Exception("阈值范围 ±1000000");
            }
            if(Page.fps<1||Page.fps>30)throw new Exception("动态帧率范围 1–30");
            if(Page.seconds<1||Page.seconds>86400||theme.ttl<1||theme.ttl>86400)throw new Exception("时长范围 1–86400 秒");
            if(!theme.pages.Any(p=>p.when==""))throw new Exception("至少保留一个无条件页面");
            if(key=="file"||key=="background")SerialPreview(()=>Trial(path,theme,Flat(theme)));
            else Validate(path,Flat(theme));
        }catch{field.SetValue(obj,old);throw;}
        Changed(before,false);
        if(new[]{"background","animation","when","key","text","external"}.Contains(key))
            win.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{if(!closed&&invalid.Count==0)Properties();}));
    }
    static readonly string[] units={"°C","GiB","MB","%","秒","℃","W"};
    static bool SplitText(string text,out string pre,out string unit,out string suffix){
        pre=unit=suffix="";
        int p=text.IndexOf("{value}",StringComparison.Ordinal);
        if(p<0)return false;
        pre=text.Substring(0,p);suffix=text.Substring(p+7);
        if((pre+suffix).IndexOfAny(new[]{'{','}'})>=0)return false;
        foreach(string u in units)if(suffix.StartsWith(u,StringComparison.Ordinal)){unit=u;suffix=suffix.Substring(u.Length);break;}
        return true;
    }
    void Affixes(Widget w){
        string pre,unit,suf;
        if(!SplitText(w.text==""&&w.key!=""?"{value}":w.text,out pre,out unit,out suf))return;
        var boxes=new[]{new TextBox{Text=pre},new TextBox{Text=unit},new TextBox{Text=suf}};
        int index=0;
        foreach(string caption in new[]{"前缀","单位","后缀"}){
            var t=boxes[index++];Row(caption).Children.Add(t);var hint=Hint();
            string initial=t.Text;
            Action commit=()=>{
                if(t.Text==initial){Invalid(t,hint,null);return;}
                if(t.Text.IndexOfAny(new[]{'{','}'})>=0){Invalid(t,hint,"请在高级模板里使用变量");return;}
                try{
                    SetValue(w,"text",boxes[0].Text+"{value}"+boxes[1].Text+boxes[2].Text);
                    initial=t.Text;Invalid(t,hint,null);
                }catch(Exception e){Invalid(t,hint,e.Message);}
            };
            t.Tag=commit;t.LostKeyboardFocus+=(s,e)=>commit();
            t.KeyDown+=(s,e)=>{if(e.Key==Key.Escape){t.Text=initial;Invalid(t,hint,null);}if(e.Key==Key.Enter)commit();};
        }
    }
    void Sample(){
        if(sample==null||W==null||ctx==IntPtr.Zero)return;
        double[] values=new double[12];vk_values(ctx,values);
        var mem=new double[3];vk_vram(ctx,mem);mem.CopyTo(values,7);
        var watts=new double[2];vk_power(ctx,watts);watts.CopyTo(values,10);
        var w=W;
        var text=String.IsNullOrEmpty(w.text)?"{value}":w.text;
        string output=Regex.Replace(text,@"\{([^{}]+)\}",m=>{
            string k=m.Groups[1].Value;if(k=="value")k=w.key;
            if(k=="time"||k=="date"||k=="hhmm")return DateTime.Now.ToString(k=="time"?"HH:mm:ss":k=="date"?"yyyy.MM.dd":"HH:mm");
            int i=Array.IndexOf(keys,k)-1;
            if(i>=0&&i<values.Length)return Double.IsNaN(values[i])?"--":values[i].ToString("F"+w.decimals,CultureInfo.InvariantCulture);
            return k=="cpu.name"||k=="gpu.name"||k.StartsWith("ext.")?"见画布":"--";
        });
        if(sample.Text!=output)sample.Text=output;
    }
    void PageFields(){
        Heading("页面");
        Field(Page,"name","名称");Field(Page,"color","底色",null,true);
        Field(Page,"background","背景文件","背景媒体|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.mp4;*.mov;*.webm;*.mkv;*.avi;*.m4v");
        if(Page.background!="")Choice(Page,"fit","缩放",new[]{"cover","contain","stretch"},new[]{"填满裁切","等比完整","拉伸"});
        Choice(Page,"animation","动效",new[]{"","orbit","wave","scan"},new[]{"无","光轨","波形","扫描线"});
        if(Page.animation!=""||Video(Page.background))Field(Page,"fps","帧率 1–30");
        if(theme.pages.Count>1){
            Heading("轮播与条件");
            if(Page.when=="")Field(Page,"seconds","停留秒数");
            Choice(Page,"when","触发指标",keys,metrics,true);
            if(Page.when.StartsWith("ext."))Field(Page,"when","外部字段");
            if(Page.when!="")Field(Page,"above","达到数值");
            Help("达到阈值时显示首个匹配页。至少保留一张普通页。");
        }
        Heading("外部数据",theme.external!="");
        Field(theme,"external","数据文件","本地数据|*.json");
        if(theme.external!="")Field(theme,"ttl","有效秒数");
        Help("本地 JSON 字段可通过 {ext.status} 引用。外部数据不随主题打包。");
        if(theme.external!=""&&!File.Exists(Local(path,theme.external)))Help("尚未找到数据文件，等写入后再显示。");
    }
    void ComponentFields(Widget w){
        bool text=w.type=="text",graphic=w.type!="rect"&&w.type!="image"&&!text;
        if(text||graphic||w.type=="image"){
            Heading("内容");
            if(w.type=="image")Field(w,"file","图片文件","图片|*.jpg;*.jpeg;*.png;*.bmp");
            else{
                Choice(w,"key","数据来源",graphic?keys.Skip(1).ToArray():keys,graphic?metrics.Skip(1).ToArray():metrics,true);
                if(text){
                    if(!w.text.Contains("{")&&w.key=="")Field(w,"text","文本");
                    else if(w.key!=""||Regex.IsMatch(w.text,@"\{(cpu|gpu|ram|vram|ext|value)")){
                        Affixes(w);Field(w,"decimals","小数位");
                    }
                    Row("实时样例").Children.Add(sample=new TextBlock{Foreground=mint});Sample();
                }else{Field(w,"min","下限");Field(w,"max","上限");}
            }
        }
        if(w.type!="image"){
            Heading("样式");Field(w,"color","颜色",null,true);
            if(text){
                Field(w,"font","字体");Field(w,"size","字号");Field(w,"weight","字重");
                Choice(w,"align","对齐",new[]{"left","center","right"},new[]{"左对齐","居中","右对齐"});
            }
            if(w.type=="graph"){
                Field(w,"fillOpacity","填充 %");
                var fade=new CheckBox{Content="向下渐隐",Foreground=secondary,IsChecked=w.gradient};
                fade.Click+=(s,e)=>Safe(()=>SetValue(w,"gradient",fade.IsChecked==true));
                Row("渐变").Children.Add(fade);
            }
            if(graphic&&w.type!="bar")Field(w,"thickness","线宽");
            if(graphic&&w.type!="graph")Field(w,"track","底槽颜色",null,true);
        }
        Heading("位置与尺寸");
        Field(w,"x","横坐标");Field(w,"y","纵坐标");Field(w,"w","宽度");Field(w,"h","高度");
        if(w.key!=""){
            Heading("告警",false);
            Field(w,"warn","阈值");Field(w,"alert","警示颜色",null,true);
        }
        Heading("高级",false);
        Field(w,"label","图层名称");
        if(text){
            Field(w,"text","文字模板");
            Help("绑定值使用 {value}。支持 {cpu.name}、{gpu.name}、{date}、{time}、{hhmm}、{cpu.temp} 和 {ext.status} 混排。多变量模板保留原文。");
        }
        if(graphic||text||w.type=="rect")Field(w,"key","指标键");
    }
    Widget Preset(string kind){
        if(kind=="time"||kind=="date"||kind=="hhmm")return new Widget{w=304,h=72,x=88,y=204,size=46,align="center",text="{"+kind+"}"};
        bool temp=kind.EndsWith(".temp"),capacity=kind.EndsWith(".used"),power=kind.EndsWith(".power");
        return new Widget{w=210,h=82,x=135,y=199,size=52,key=kind,text="{value}"+(temp?"°C":power?"W":capacity?" GiB":"%"),
            decimals=capacity?1:0,align="center",warn=temp?80:(capacity||power)?1e9:90,color=(kind.StartsWith("gpu")||kind.StartsWith("vram"))?"#FF985B":"#48E4CF"};
    }
    void InsertPreset(string k){
        if(Page.items.Count>=128)throw new Exception("每页最多 128 层");
        if(kinds.Contains(k)){Add(k);return;}
        var before=Json();Page.items.Add(Preset(k));Select(Page.items.Count-1);Changed(before);
    }
    void Components(){
        var popup=new Popup{PlacementTarget=Find<Button>("Add"),Placement=PlacementMode.Right,StaysOpen=false,AllowsTransparency=true};
        var panel=new StackPanel();
        popup.Child=new Border{Background=BrushOf("#202B3D"),CornerRadius=new CornerRadius(8),Padding=new Thickness(12),Child=panel};
        Action<string,string[],string[]> group=(caption,ids,names)=>{
            panel.Children.Add(new TextBlock{Text=caption,Foreground=mint,Margin=new Thickness(5,6,0,7)});
            var grid=new UniformGrid{Columns=2};panel.Children.Add(grid);
            for(int i=0;i<ids.Length;i++){
                string id=ids[i];var b=new Button{Content=names[i],Margin=new Thickness(3),MinWidth=114};
                b.Click+=(s,e)=>{popup.IsOpen=false;Safe(()=>InsertPreset(id));};grid.Children.Add(b);
            }
        };
        group("硬件监控",keys.Skip(1).Take(6).ToArray(),metrics.Skip(1).Take(6).ToArray());
        group("功耗",new[]{"cpu.power","gpu.power"},new[]{"CPU 功耗","GPU 功耗"});
        group("独立显存",keys.Skip(8).Take(2).ToArray(),metrics.Skip(8).Take(2).ToArray());
        group("日期与时间",new[]{"time","hhmm","date"},new[]{"时分秒","时分","日期"});
        group("基础组件",kinds,new[]{"文字","进度条","圆环","历史曲线","色块","图片"});
        popup.IsOpen=true;
    }
}


