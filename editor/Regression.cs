using System;
using System.Linq;
using System.IO;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
partial class Studio {
    int testFlushes;
    void SyncTest(){
        string initial=File.ReadAllText(Entry);
        var toggle=Find<System.Windows.Controls.CheckBox>("Sync");
        toggle.IsChecked=true;
        Choose(Page.items.Take(2));
        BeginMove(false);dragging=true;
        Transform(1,1,false);Transform(2,2,false);
        Check(!sync.IsEnabled&&File.ReadAllText(Entry)==initial,"mid-drag publish");
        Release();
        SetValue(Page,"color","#112233");SetValue(Page,"color","#101121");
        Check(sync.IsEnabled&&File.ReadAllText(Entry)==initial,"debounce");
        var frame=new DispatcherFrame();var delay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1100)};
        delay.Tick+=(s,e)=>{delay.Stop();frame.Continue=false;};delay.Start();
        Dispatcher.PushFrame(frame);
        Check(testFlushes==1&&File.ReadAllText(Entry).Contains("#101121"),"sync flush count");
        toggle.IsChecked=false;Load(path);Publish();
    }
    void DeleteKeyTest(){
        var initialState=Json();
        int total=Page.items.Count;
        var source=PresentationSource.FromVisual(win);
        Action<UIElement> pressDelete=target=>{
            var e=new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,Key.Delete){
                RoutedEvent=Keyboard.PreviewKeyDownEvent
            };
            target.RaiseEvent(e);
        };
        Select(Page.items.FindIndex(w=>w.key=="cpu.temp"));
        var active=W;
        var input=section.Children.OfType<DockPanel>().SelectMany(row=>row.Children.OfType<TextBox>()).First();
        pressDelete(input);Check(Json()==initialState,"Delete captured text input");
        active.locked=true;pressDelete(board);Check(Page.items.Contains(active),"Delete bypassed lock");
        active.locked=false;
        pressDelete(board);
        Check(!Page.items.Contains(active)&&Page.items.Count==total-1,"canvas Delete");
        Travel(undo,redo);Check(Json()==initialState,"Delete undo");
        Choose(Page.items.Take(2));Populate();
        pressDelete(Find<ScrollViewer>("Viewport"));
        Check(Page.items.Count==total-2,"viewport multi Delete");
        Travel(undo,redo);Check(Json()==initialState,"multi Delete undo");
        Select(-1);pressDelete(board);Check(Json()==initialState,"Delete without selection");
        Load(path);
        File.AppendAllText(Path.Combine(home,"test.log"),"Delete input, lock, canvas, multi, undo PASS\n");
    }
    static void Shot(System.Windows.FrameworkElement content,string name,double scale=1){
        content.UpdateLayout();
        var snap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)(content.ActualWidth*scale),(int)(content.ActualHeight*scale),
            96*scale,96*scale,System.Windows.Media.PixelFormats.Pbgra32);
        snap.Render(content);var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(snap));
        using(var f=File.Create(Path.Combine(home,name+".png")))png.Save(f);
    }
    static void Offscreen(System.Windows.Window w){
        w.ShowInTaskbar=false;w.ShowActivated=false;w.WindowStartupLocation=System.Windows.WindowStartupLocation.Manual;
        w.Left=-16000;w.Top=-16000;
    }
    static int LifeTest(string dir,string mode){
        if(!new[]{"close","discard","interrupt","ui"}.Contains(mode))return 2;
        isolated=true;home=Path.GetFullPath(dir);
        if(!File.Exists(Path.Combine(home,"test-only.marker")))return 2;
        try{
            var app=new System.Windows.Application{ShutdownMode=System.Windows.ShutdownMode.OnMainWindowClose};
            var studio=new Studio(Path.Combine(home,"input.json"));
            Offscreen(studio.win);studio.win.Show();
            Check(studio.ctx!=IntPtr.Zero,"initial preview");
            studio.Publish();
            Check(!studio.Dirty(),"false dirty after preview");
            var stage=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1250)};
            int step=0;
            stage.Tick+=(s,e)=>{
                File.AppendAllText(Path.Combine(home,"test.log"),"step "+step+"\n");
                try{
                    if(mode=="ui"){
                        if(step++==0){
                            studio.DeleteKeyTest();
                            studio.Status("本地预览  ·  保存草稿不会改变当前显示");
                            studio.Select(studio.Page.items.FindIndex(x=>x.key=="cpu.temp"));
                            studio.win.Width=1250;studio.win.Height=830;
                        }else if(step==2){
                            Shot((System.Windows.FrameworkElement)studio.win.Content,"inspector");
                            studio.Select(-1);studio.win.Width=880;studio.win.Height=590;
                        }else if(step==3){
                            Shot((System.Windows.FrameworkElement)studio.win.Content,"small",1.5);
                            studio.Suspend();Func<string> target,op;
                            var dlg=studio.LibraryWindow(out target,out op);
                            Offscreen(dlg);dlg.Show();
                            dlg.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.SystemIdle,new Action(()=>{
                                try{Shot((System.Windows.FrameworkElement)dlg.Content,"library");dlg.Close();File.AppendAllText(Path.Combine(home,"test.log"),"library close\n");}
                                catch(Exception ex){File.WriteAllText(Path.Combine(home,"editor-error.txt"),ex.ToString());app.Shutdown(1);}
                            }));
                        }else{stage.Stop();Check(!studio.Dirty()&&!studio.Publish(),"inspector dirtied or republished file");studio.win.Close();Check(studio.closed,"UI close cancelled");File.AppendAllText(Path.Combine(home,"test.log"),"main close\n");}
                        return;
                    }
                    if(!File.Exists(Path.Combine(home,"bench.ready")))return;
                    stage.Stop();
                    if(mode=="interrupt")Environment.Exit(17); // Only this isolated test process; skip Closed and Dispose.
                    if(mode=="discard"){
                        studio.InsertPreset("time");studio.discardOnClose=true;
                        Check(studio.Dirty(),"expected unsaved changes");
                    }
                    studio.win.Close();
                    Check(studio.closed&&studio.ctx==IntPtr.Zero,"preview leak");
                }catch(Exception ex){File.WriteAllText(Path.Combine(home,"editor-error.txt"),ex.ToString());app.Shutdown(1);}
            };
            stage.Start();return app.Run();
        }catch(Exception ex){File.WriteAllText(Path.Combine(home,"editor-error.txt"),ex.ToString());return 1;}
    }
    static void Check(bool pass,string name){if(!pass)throw new Exception(name);}
    partial void TestStages(string dir){
        SyncTest();string start=Json();
        Choose(Page.items.Take(3));Group(true);Check(chosen.Count==3&&W.group!="","group");
        var old=Json();int n=undo.Count;
        BeginMove(false);Transform(1,1,false);Transform(2,2,false);Changed(old);
        Check(undo.Count==n+1,"single undo step");
        Travel(undo,redo);Check(Json()==old,"undo group");
        Choose(Page.items.Take(3));CopyLayers();Paste();Check(chosen.Count==3&&W.group!=Page.items[0].group,"paste group");
        BeginMove(true);Transform(-45,-16,false);Changed(dragBefore);
        Check(Bounds(chosen).Width==bounds.Width-45,"resize");
        Group(false);Arrange("横中");SortAt(Page.items[0],false);Check(Page.items[0]==chosen[0],"sort");
        W.locked=true;string locked=Json();Modify("删除");Check(locked==Json(),"lock");
        W.locked=false;int guide;resizing=false;Check(Snap(1,30,true,out guide)==0&&guide==0,"snap");
        Zoom(.25);Zoom(0);
        Load(path);Check(Json()==start,"draft changed");
        foreach(string k in new[]{"cpu.temp","gpu.temp","gpu.load","cpu.load","cpu.power","gpu.power","ram.load","ram.used","date","time","hhmm"}){
            InsertPreset(k);Check(Reload(),"preset "+k);
        }
        string mixed="{cpu.name} {gpu.name} 温度 {cpu.temp}°  {time} / {ext.name}";
        SetValue(W,"text",mixed);Check(Parse(Flat(theme)).pages[0].items.Last().text==mixed,"mixed template");
        string pre,unit,tail;
        Check(SplitText("GPU {value}°C 峰值",out pre,out unit,out tail)&&unit=="°C"&&pre=="GPU "&&tail==" 峰值","affix");
        string checkedState=Json();
        foreach(var entry in new System.Collections.Generic.Dictionary<string,object>{{"x",470},{"size",305},{"text","{unknown}"},{"decimals",4},{"key","wrong"}}){
            bool failed=false;try{SetValue(W,entry.Key,entry.Value);}catch{failed=true;}
            Check(failed&&Json()==checkedState,"invalid "+entry.Key);
        }
        Load(path);Select(-1);
        string sub=Path.Combine(dir,"中文 目录");Directory.CreateDirectory(sub);
        string image=Path.Combine(sub,"图 样.png");
        var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(raster));
        using(var output=File.Create(image))png.Save(output);
        InsertFile(image,true,new System.Windows.Point());
        InsertFile(image,false,new System.Windows.Point(50,50));
        theme.external="实时 私密.json";
        File.WriteAllText(Path.Combine(dir,theme.external),"{\"status\":\"PRIVATE\"}");
        string zip=Path.Combine(dir,"同名 中文.zip");ExportPack(path,theme,zip);
        using(var archive=System.IO.Compression.ZipFile.OpenRead(zip)){
            Check(archive.Entries.Count==2,"asset dedup");
            using(var input=new StreamReader(archive.GetEntry("project.vkstudio").Open()))
                Check(!input.ReadToEnd().Contains("私密"),"external data leaked");
        }
        string imported=ImportPack(zip),another=ImportPack(zip);
        Check(imported!=another&&File.Exists(imported),"collision");
        Load(imported);Check(theme.external==""&&File.Exists(Local(path,Page.background)),"import");
        Check(Thumbnail(imported)!=null&&Thumbnail(imported)!=null,"thumbnail");
        Check(File.Exists(CloneProject(DefaultFile())),"default copy");
        foreach(string file in Builtins){
            var input=ReadTheme(file);string flat=Flat(input);
            Check(Flat(Parse(flat))==flat,"round trip "+file);
            Trial(file,input,flat);
        }
        prefs.stars.Add(imported);WritePrefs();ReadPrefs();Check(prefs.stars.Contains(imported),"favourite");
        string bad=Path.Combine(dir,"unsafe.zip");
        using(var archive=System.IO.Compression.ZipFile.Open(bad,System.IO.Compression.ZipArchiveMode.Create))archive.CreateEntry("../illegal");
        bool rejected=false;try{ImportPack(bad);}catch{rejected=true;}Check(rejected,"zip traversal");
        string held2=File.ReadAllText(Entry);Page.background="missing.png";
        rejected=false;try{Publish();}catch{rejected=true;}
        Check(rejected&&File.ReadAllText(Entry)==held2,"missing asset rollback");
        Load(Path.Combine(dir,"editor-test.vkstudio"));Select(-1);
    }
}


