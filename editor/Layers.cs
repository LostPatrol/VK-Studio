using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using Shape=System.Windows.Shapes.Rectangle;

partial class Studio {
    List<Widget> chosen=new List<Widget>(),clipboard=new List<Widget>();
    string clipPath,dragBefore;
    Dictionary<Widget,Rect> initial;
    Rect bounds;
    Point layerOrigin;
    Widget pending;
    bool marquee,pendingSync;
    double zoom;
    Canvas Marks=>Find<Canvas>("Marks");
    static Rect Box(Widget w)=>new Rect(w.x,w.y,w.w,w.h);
    static Rect Bounds(IEnumerable<Widget> items)=>items.Aggregate(Rect.Empty,(r,w)=>Rect.Union(r,Box(w)));
    bool Editable=>chosen.Count>0&&!chosen.Any(w=>w.locked);
    static string NameOf(Widget w){
        if(!String.IsNullOrWhiteSpace(w.label))return w.label;
        int k=Array.IndexOf(keys,w.key),i=Array.IndexOf(kinds,w.type);
        string metric=k>0?metrics[k]:w.key;
        string label=i<0?"组件":labels[i];
        if(w.type=="image")return "图片 · "+Path.GetFileName(w.file);
        if(w.type=="rect")return w.w<=5||w.h<=5?"分隔线":"色块";
        if(w.text=="{time}"||w.text=="{hhmm}")return "时间";
        if(w.text=="{date}")return "日期";
        if(w.text.Contains("{ram.used}"))return "内存容量";
        return (metric!=""?metric+" · "+label:label+" · "+w.text);
    }
    void Choose(IEnumerable<Widget> items){
        var set=new HashSet<Widget>(items);
        var groups=new HashSet<string>(set.Where(w=>!String.IsNullOrEmpty(w.group)).Select(w=>w.group));
        chosen=Page.items.Where(w=>set.Contains(w)||groups.Contains(w.group)).ToList();
        selected=chosen.Count==0?-1:Page.items.IndexOf(chosen.Last());
        pageTab=selected<0;
    }
    void Select(int i){
        if(cycling){cycling=false;Queue();}
        Choose(i<0?new Widget[0]:new[]{Page.items[i]});Populate();Find<ScrollViewer>("Scroll").ScrollToTop();
    }
    void SelectLayers(){
        if(listing)return;
        if(cycling){cycling=false;Queue();}
        Choose(layers.SelectedItems.Cast<FrameworkElement>().Select(o=>(Widget)o.Tag).ToList());
        listing=true;
        foreach(FrameworkElement item in layers.Items)
            if(chosen.Contains((Widget)item.Tag)&&!layers.SelectedItems.Contains(item))layers.SelectedItems.Add(item);
        listing=false;Properties();Outline();LayerState();
    }
    FrameworkElement LayerRow(Widget w){
        var row=new DockPanel{Tag=w,Background=Brushes.Transparent,LastChildFill=true};
        Action<bool,string,string,Action> toggle=(on,caption,hint,change)=>{
            var b=new Button{Content=caption,Padding=new Thickness(4,2,4,2),Margin=new Thickness(2,0,0,0),FontSize=11,
                Foreground=on?mint:secondary,ToolTip=hint,Background=BrushOf("#232F40"),Focusable=false};
            b.Click+=(s,e)=>Safe(()=>{var old=Json();change();Changed(old);});
            DockPanel.SetDock(b,Dock.Right);row.Children.Add(b);
        };
        toggle(w.locked,w.locked?"锁":"开","锁定或解锁",()=>w.locked=!w.locked);
        toggle(w.visible,w.visible?"显":"隐","显示或隐藏",()=>w.visible=!w.visible);
        string title=(String.IsNullOrEmpty(w.group)?"":"▥  ")+NameOf(w);
        row.Children.Add(new TextBlock{Text=title,Opacity=w.visible?1:.55,ToolTip=title+" · 双击重命名",TextTrimming=TextTrimming.CharacterEllipsis});
        row.PreviewMouseLeftButtonDown+=(s,e)=>{
            if(Ancestor<Button>(e.OriginalSource as DependencyObject)!=null)return;
            if(e.ClickCount==2){Rename(w);e.Handled=true;return;}
            pending=w;layerOrigin=e.GetPosition(layers);
        };
        return row;
    }
    void Rename(Widget w){
        var input=new TextBox{Text=w.label==""?NameOf(w):w.label,MinWidth=260,Margin=new Thickness(18)};
        var ok=new Button{Content="确定",IsDefault=true,Margin=new Thickness(18,0,18,16)};
        var panel=new StackPanel();panel.Children.Add(input);panel.Children.Add(ok);
        var dlg=new Window{Owner=win,Title="图层名称 · 清空恢复自动名称",Background=dark,Content=panel,SizeToContent=SizeToContent.WidthAndHeight,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        ok.Click+=(s,e)=>dlg.DialogResult=true;dlg.Loaded+=(s,e)=>{input.Focus();input.SelectAll();};
        if(dlg.ShowDialog()==true){var old=Json();w.label=input.Text.Trim();Changed(old);}
    }
    static T Ancestor<T>(DependencyObject d) where T:DependencyObject{
        while(d!=null&&!(d is T))d=VisualTreeHelper.GetParent(d);
        return d as T;
    }
    void LayerState(){
        foreach(string id in new[]{"Up","Down","Remove","Duplicate","Group","Ungroup"})Find<Button>(id).IsEnabled=Editable;
        Find<Button>("Group").IsEnabled=Editable&&chosen.Count>1;
        Find<Button>("Ungroup").IsEnabled=Editable&&chosen.Any(w=>w.group!="");
        Find<Button>("Up").IsEnabled=Editable&&!chosen.Contains(Page.items.LastOrDefault());
        Find<Button>("Down").IsEnabled=Editable&&!chosen.Contains(Page.items.FirstOrDefault());
    }
    void Group(bool join){
        if(!Editable||join&&chosen.Count<2)return;
        string old=Json(),id=join?Guid.NewGuid().ToString("N"):"";
        foreach(var w in chosen)w.group=id;
        Changed(old);
    }
    void CopyLayers(){clipboard=Copy(chosen);clipPath=path;}
    void Paste(){
        if(clipboard.Count==0)return;
        if(Page.items.Count+clipboard.Count>128)throw new Exception("每页最多 128 层");
        var old=Json();var next=Copy(clipboard);
        var ids=new Dictionary<string,string>();var r=Bounds(next);
        foreach(var w in next){
            if(w.file!="")w.file=Relative(path,Local(clipPath,w.file));
            if(w.group!=""){
                if(!ids.ContainsKey(w.group))ids[w.group]=Guid.NewGuid().ToString("N");
                w.group=ids[w.group];
            }
            w.x+=Math.Min(8,480-(int)r.Right);w.y+=Math.Min(8,480-(int)r.Bottom);
        }
        Page.items.AddRange(next);Choose(next);Changed(old);
    }
    void Modify(string action){
        if(!Editable)return;
        if(action=="复制"){CopyLayers();Paste();return;}
        var old=Json();var list=Page.items;
        if(action=="删除"){list.RemoveAll(chosen.Contains);Choose(new Widget[0]);}
        else{
            int step=action=="上移"?1:-1;
            foreach(var w in step>0?chosen.AsEnumerable().Reverse():chosen){
                int i=list.IndexOf(w),j=i+step;
                if(j<0||j>=list.Count||chosen.Contains(list[j]))continue;
                list.RemoveAt(i);list.Insert(j,w);
            }
            Choose(chosen);
        }
        Changed(old);
    }
    void SortAt(Widget target,bool above){
        if(!Editable||target==null||chosen.Contains(target))return;
        var old=Json();Page.items.RemoveAll(chosen.Contains);
        Page.items.InsertRange(Page.items.IndexOf(target)+(above?1:0),chosen);Choose(chosen);Changed(old);
    }
    void Arrange(string op){
        if(!Editable)return;
        bool horizontal=op.StartsWith("横");
        string old=Json();var r=chosen.Count==1?new Rect(0,0,480,480):Bounds(chosen);
        // Treat a group as one object for alignment and spacing.
        var parts=chosen.GroupBy(w=>w.group==""?(object)w:w.group).Select(g=>new{items=g,box=Bounds(g)})
            .OrderBy(g=>horizontal?g.box.X:g.box.Y).ToList();
        if(parts.Count==1)r=new Rect(0,0,480,480);
        if(op.EndsWith("分布")&&parts.Count<3){Status("等距分布需要至少三个独立对象",true);return;}
        double start=horizontal?r.X:r.Y,len=horizontal?r.Width:r.Height;
        double gap=(len-parts.Sum(g=>horizontal?g.box.Width:g.box.Height))/Math.Max(1,parts.Count-1),cursor=start;
        if(op.EndsWith("分布")&&gap<0){Status("空间不足，请先拉开两端对象",true);return;}
        foreach(var g in parts){
            double width=horizontal?g.box.Width:g.box.Height;
            double target=op.EndsWith("分布")?cursor:op.EndsWith("中")?start+(len-width)/2:op.EndsWith("末")?start+len-width:start;
            int delta=(int)Math.Round(target-(horizontal?g.box.X:g.box.Y));
            foreach(var w in g.items)if(horizontal)w.x+=delta;else w.y+=delta;
            cursor+=width+gap;
        }
        Changed(old);
    }
    void Mark(Rect r,string color){
        var a=new Shape{Width=Math.Max(1,r.Width),Height=Math.Max(1,r.Height),Stroke=BrushOf(color),StrokeThickness=1};
        Canvas.SetLeft(a,r.X);Canvas.SetTop(a,r.Y);Marks.Children.Add(a);
    }
    void Outline(){
        Marks.Children.Clear();
        var box=Find<Border>("Box");var grip=Find<Shape>("Grip");var pos=Find<TextBlock>("Position");
        bool show=chosen.Count>0&&!cycling&&!pageTab;
        box.Visibility=show?Visibility.Visible:Visibility.Collapsed;grip.Visibility=show&&Editable?Visibility.Visible:Visibility.Collapsed;
        if(!show){pos.Text="拖动框选  ·  Ctrl 多选  ·  拖入图片或视频";return;}
        var r=Bounds(chosen);
        if(chosen.Count>1)foreach(var w in chosen)Mark(Box(w),"#88B6FFE7");
        Canvas.SetLeft(box,r.X);Canvas.SetTop(box,r.Y);box.Width=r.Width;box.Height=r.Height;
        Canvas.SetLeft(grip,r.Right-10);Canvas.SetTop(grip,r.Bottom-10);
        pos.Text=$"{chosen.Count} 层    X {r.X}    Y {r.Y}    ·    {r.Width} × {r.Height} px"+(Editable?"":"   已锁定");
    }
    int Snap(int start,int size,bool horizontal,out int guide){
        guide=-1;if(Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))return start;
        var edges=new List<double>{0,240,480};
        foreach(var w in Page.items.Where(w=>w.visible&&!chosen.Contains(w))){
            double at=horizontal?w.x:w.y,len=horizontal?w.w:w.h;
            edges.AddRange(new[]{at,at+len/2,at+len});
        }
        double best=4;int result=start;
        foreach(double edge in edges)foreach(double shift in resizing?new double[]{size}:new[]{0,size/2.0,size}){
            double diff=edge-start-shift;
            if(Math.Abs(diff)>=best)continue;
            best=Math.Abs(diff);guide=(int)edge;result=start+(int)Math.Round(diff);
        }
        return result;
    }
    void Transform(int dx,int dy,bool snap){
        int x=(int)bounds.X,y=(int)bounds.Y,w=(int)bounds.Width,h=(int)bounds.Height,a=-1,b=-1;
        if(resizing){
            w+=dx;h+=dy;
            if(snap){w+=Snap(x,w,true,out a)-x;h+=Snap(y,h,false,out b)-y;}
            w=Math.Max(1,Math.Min(480-x,w));h=Math.Max(1,Math.Min(480-y,h));
        }else{
            x+=dx;y+=dy;
            if(snap){x=Snap(x,w,true,out a);y=Snap(y,h,false,out b);}
            x=Clamp(x,480-w);y=Clamp(y,480-h);
        }
        foreach(var pair in initial){
            var item=pair.Key;var r=pair.Value;
            item.x=Math.Min(x+w-1,x+(int)Math.Round((r.X-bounds.X)*w/bounds.Width));
            item.y=Math.Min(y+h-1,y+(int)Math.Round((r.Y-bounds.Y)*h/bounds.Height));
            item.w=Math.Max(1,Math.Min(x+w-item.x,(int)Math.Round(r.Width*w/bounds.Width)));
            item.h=Math.Max(1,Math.Min(y+h-item.y,(int)Math.Round(r.Height*h/bounds.Height)));
            if(ctx!=IntPtr.Zero)vk_move(ctx,page,Page.items.IndexOf(item),item.x,item.y,item.w,item.h);
        }
        Outline();
        if(a>=0)Mark(new Rect(Math.Min(a,479),0,1,480),"#FFB779");
        if(b>=0)Mark(new Rect(0,Math.Min(b,479),480,1),"#FFB779");
        if(ctx!=IntPtr.Zero&&!Video(Page.background))Tick();
    }
    void BeginMove(bool scale){
        resizing=scale;bounds=Bounds(chosen);initial=chosen.ToDictionary(w=>w,Box);dragBefore=Json();
    }
    void Press(object sender,MouseButtonEventArgs e){
        // Keep the viewport from reclaiming keyboard focus after selecting a layer.
        e.Handled=true;
        board.Focus();end=origin=e.GetPosition(board);
        if(cycling){Select(-1);return;}
        var r=Bounds(chosen);
        bool scale=!pageTab&&Editable&&new Rect(r.Right-12,r.Bottom-12,15,15).Contains(origin);
        bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        int hit=Page.items.FindLastIndex(w=>w.visible&&!w.locked&&Box(w).Contains(origin));
        marquee=!scale&&(hit<0||Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        if(!marquee&&!scale){
            var w=Page.items[hit];
            if(ctrl){
                if(chosen.Contains(w))Choose(chosen.Where(t=>t!=w&&(w.group==""||w.group!=t.group)));
                else Choose(chosen.Concat(new[]{w}));
                Populate();return;
            }
            if(!chosen.Contains(w)||pageTab)Select(hit);
        }
        if(!marquee&&!Editable)return;
        pendingSync=sync.IsEnabled;sync.Stop();BeginMove(scale);dragging=true;board.CaptureMouse();
    }
    Point end;
    void Drag(object sender,MouseEventArgs e){
        if(!dragging)return;
        end=e.GetPosition(board);var d=end-origin;
        if(marquee){Marks.Children.Clear();Mark(new Rect(origin,end),"#65EAD3");return;}
        Transform((int)Math.Round(d.X),(int)Math.Round(d.Y),true);
    }
    void Release(){
        if(!dragging)return;dragging=false;board.ReleaseMouseCapture();
        if(marquee){
            var area=new Rect(origin,end);
            var hit=Page.items.Where(w=>w.visible&&!w.locked&&area.Width>2&&area.Height>2&&area.Contains(Box(w)));
            Choose(Keyboard.Modifiers.HasFlag(ModifierKeys.Control)?chosen.Concat(hit):hit);
            Populate();
        }else{Changed(dragBefore);Outline();}
        if(pendingSync||dragBefore!=Json())Schedule();
    }
    void KeyPress(object sender,KeyEventArgs e){
        bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control),shift=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if(ctrl&&e.Key==Key.S){board.Focus();Safe(()=>Save(shift));e.Handled=true;return;}
        if(dragging||Keyboard.FocusedElement is TextBox||e.OriginalSource is TextBox||
           Keyboard.FocusedElement is ComboBox||e.OriginalSource is ComboBox)return;
        // A selection survives focus changes when the inspector or viewport is rebuilt.
        if(e.Key==Key.Delete&&!ctrl&&!cycling&&!pageTab&&Editable){
            e.Handled=true;
            if(!e.IsRepeat)Safe(()=>Modify("删除"));
            return;
        }
        Action act=null;
        if(ctrl){
            switch(e.Key){
                case Key.Z:act=()=>Travel(undo,redo);break;
                case Key.Y:act=()=>Travel(redo,undo);break;
                case Key.G:act=()=>Group(!shift);break;
                case Key.C:act=CopyLayers;break;
                case Key.V:act=Paste;break;
                case Key.D:act=()=>Modify("复制");break;
                case Key.A:act=()=>{Choose(Page.items.Where(w=>!w.locked));Populate();};break;
                case Key.Enter:act=()=>Apply();break;
            }
        }else if((board.IsKeyboardFocusWithin||layers.IsKeyboardFocusWithin)&&W!=null){
            if(e.Key==Key.F2)act=()=>Rename(W);
            int n=shift?10:1,dx=e.Key==Key.Left?-n:e.Key==Key.Right?n:0,dy=e.Key==Key.Up?-n:e.Key==Key.Down?n:0;
            if(Editable&&(dx!=0||dy!=0))act=()=>{BeginMove(false);Transform(dx,dy,false);Changed(dragBefore);};
        }
        if(act!=null){e.Handled=true;Safe(act);}
    }
    void Zoom(double delta){
        var view=Find<Viewbox>("Scale");var scroll=Find<ScrollViewer>("Viewport");
        zoom=delta==0?0:Math.Max(.25,Math.Min(4,(zoom==0?view.ActualWidth/480:zoom)+delta));
        view.Width=view.Height=zoom==0?double.NaN:480*zoom;
        scroll.HorizontalScrollBarVisibility=scroll.VerticalScrollBarVisibility=zoom==0?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto;
        Find<Button>("Fit").Content=zoom==0?"适应":zoom.ToString("P0");
    }
    void InsertFile(string file,bool background,Point pos){
        CheckAsset(file,background);var before=Json();
        if(background){Page.background=Relative(path,file);pageTab=true;}
        else{
            if(Page.items.Count>=128)throw new Exception("每页最多 128 层");
            var w=new Widget{type="image",file=Relative(path,file),x=Clamp((int)pos.X-96,288),y=Clamp((int)pos.Y-96,288),w=192,h=192};
            Page.items.Add(w);Choose(new[]{w});
        }
        try{SerialPreview(()=>Trial(path,theme,Flat(theme)));}catch{theme=Parse(before);Select(-1);throw;}
        Changed(before);
    }
    void SetupLayers(){
        On("Shortcuts",()=>MessageBox.Show(win,"Ctrl + S  保存草稿    Ctrl + Shift + S  另存为    Ctrl + Enter  应用\nCtrl + 单击多选    Shift + 拖动框选    Alt 暂停吸附\n方向键 1 px    Shift 加速 10 px    F2 重命名\nCtrl + G 组合    Ctrl + Shift + G 解组    Ctrl + A 全选\nCtrl + C / V 复制粘贴    Ctrl + D 创建副本    Delete 删除\nCtrl + Z / Y 撤销与重做","快捷键"));
        layers.SelectionMode=SelectionMode.Extended;
        layers.SelectionChanged+=(s,e)=>SelectLayers();
        layers.PreviewMouseMove+=(s,e)=>{
            if(pending==null||e.LeftButton!=MouseButtonState.Pressed||(e.GetPosition(layers)-layerOrigin).Length<6)return;
            var pick=pending;pending=null;
            if(!chosen.Contains(pick))Select(Page.items.IndexOf(pick));
            if(Editable)DragDrop.DoDragDrop(layers,new DataObject("VK.Layer",true),DragDropEffects.Move);
        };
        layers.PreviewMouseLeftButtonUp+=(s,e)=>pending=null;
        layers.AllowDrop=true;layers.Drop+=(s,e)=>{
            if(!e.Data.GetDataPresent("VK.Layer"))return;
            var row=Ancestor<ListBoxItem>(e.OriginalSource as DependencyObject);
            if(row!=null)SortAt((Widget)((FrameworkElement)row.Content).Tag,e.GetPosition(row).Y<row.ActualHeight/2);
        };
        board.AllowDrop=true;board.Drop+=(s,e)=>Safe(()=>{
            var list=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(list==null||list.Length!=1)throw new Exception("请拖入单个本地素材");
            var file=list[0];bool bg=Video(file);
            if(!bg){
                var answer=MessageBox.Show(win,"作为页面背景？选择“否”添加图片图层。","导入图片",MessageBoxButton.YesNoCancel);
                if(answer==MessageBoxResult.Cancel)return;bg=answer==MessageBoxResult.Yes;
            }
            InsertFile(file,bg,e.GetPosition(board));
        });
        On("Plus",()=>Zoom(.25));On("Minus",()=>Zoom(-.25));On("Fit",()=>Zoom(0));
        On("Group",()=>Group(true));On("Ungroup",()=>Group(false));
        On("Align",()=>{
            var menu=new ContextMenu();
            foreach(string name in new[]{"左对齐","水平居中","右对齐","顶部对齐","垂直居中","底部对齐","水平等距分布","垂直等距分布"}){
                string op=new[]{"横首","横中","横末","纵首","纵中","纵末","横分布","纵分布"}[menu.Items.Count];
                var m=new MenuItem{Header=name};m.Click+=(s,e)=>Safe(()=>Arrange(op));menu.Items.Add(m);
            }
            menu.IsOpen=true;
        });
    }
}
