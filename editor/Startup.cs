using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;

partial class Studio {
    static string StartupSid=>WindowsIdentity.GetCurrent().User.Value;
    static string TaskName(bool cpu)=>"VK Studio "+(cpu?"CPU ":"Display ")+StartupSid;
    static string StudioExe=>Path.Combine(bin,"VK-Studio.exe");
    const string TaskSource="VK Studio / Logon v1";
    const int InteractiveToken=3;

    static dynamic Scheduler(){
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
        service.Connect();
        return service;
    }
    static dynamic FindTask(dynamic root,bool cpu){
        try{
            dynamic task=root.GetTask(TaskName(cpu));
            if(task.Definition.RegistrationInfo.Source!=TaskSource)
                throw new InvalidOperationException("存在同名的其他计划任务，已保留");
            return task;
        }catch(Exception ex) when(ex.HResult==unchecked((int)0x80070002)){return null;}
    }
    static dynamic LogonTask(dynamic service,bool cpu,string path){
        dynamic task=service.NewTask(0);
        task.RegistrationInfo.Source=TaskSource;
        task.RegistrationInfo.Description=cpu?"VK Studio · 登录后读取 CPU 温度":"VK Studio · 登录后恢复上次发布的水冷屏主题";
        task.Principal.UserId=StartupSid;
        task.Principal.LogonType=InteractiveToken;
        task.Principal.RunLevel=cpu?1:0;
        task.Settings.MultipleInstances=2; // IgnoreNew
        task.Settings.ExecutionTimeLimit="PT0S";
        task.Settings.DisallowStartIfOnBatteries=false;
        task.Settings.StopIfGoingOnBatteries=false;
        task.Settings.StartWhenAvailable=true;
        dynamic trigger=task.Triggers.Create(9); // TASK_TRIGGER_LOGON
        trigger.UserId=StartupSid;
        dynamic action=task.Actions.Create(0);
        action.Path=path;
        action.WorkingDirectory=Path.GetDirectoryName(path);
        action.Arguments=cpu?"startup":"--startup-display";
        return task;
    }
    // The elevated task must never run an executable from the writable project.
    static string ProtectedSampler(bool install){
        using(var stream=typeof(Studio).Assembly.GetManifestResourceStream("vk-cpu.exe")){
            string digest=Hash(stream);
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"VK Studio",digest);
            string file=Path.Combine(dir,"vk-cpu.exe");
            if(install){
                Directory.CreateDirectory(dir);
                if(!File.Exists(file)){
                    stream.Position=0;
                    using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        stream.CopyTo(output);
                }
                using(var input=File.OpenRead(file))
                    if(Hash(input)!=digest)throw new IOException("计划任务测温文件校验失败");
            }
            return file;
        }
    }
    static bool CurrentAccount(string user){
        if(String.IsNullOrEmpty(user))return false;
        if(user.StartsWith("S-1-",StringComparison.OrdinalIgnoreCase))return Same(user,StartupSid);
        return Same(new NTAccount(user).Translate(typeof(SecurityIdentifier)).Value,StartupSid);
    }
    static bool MatchesTask(dynamic registered,bool cpu,string file){
        if(registered==null||!registered.Enabled||!File.Exists(file))return false;
        dynamic t=registered.Definition;
        if(t.Actions.Count!=1||t.Triggers.Count!=1||t.Principal.LogonType!=InteractiveToken||
           t.Principal.RunLevel!=(cpu?1:0))return false;
        dynamic trigger=t.Triggers[1],action=t.Actions[1];
        if(!trigger.Enabled || trigger.Type!=9)return false;
        string delay=trigger.Delay;
        return (String.IsNullOrEmpty(delay)||delay=="PT0S")&&
            CurrentAccount(trigger.UserId)&&CurrentAccount(t.Principal.UserId)&&
            action.Type==0&&Same(action.Path,file)&&
            action.Arguments==(cpu?"startup":"--startup-display");
    }
    static bool StartupEnabled(){
        dynamic root=Scheduler().GetFolder(@"\");
        return MatchesTask(FindTask(root,true),true,ProtectedSampler(false))&&
               MatchesTask(FindTask(root,false),false,StudioExe);
    }
    static void ConfigureStartup(bool enable,string sid){
        if(sid!=StartupSid||!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("请使用当前登录账户的管理员权限");
        dynamic service=Scheduler(),root=service.GetFolder(@"\");
        dynamic cpu=FindTask(root,true),lcd=FindTask(root,false);
        if(!enable){
            if(cpu!=null)root.DeleteTask(TaskName(true),0);
            if(lcd!=null)root.DeleteTask(TaskName(false),0);
            return;
        }
        if(!File.Exists(Entry)||!File.Exists(Path.Combine(bin,"vk-lcd.exe")))
            throw new IOException("请先应用一次主题，并确认显示程序存在");
        string file=ProtectedSampler(true);
        dynamic high=LogonTask(service,true,file),low=LogonTask(service,false,StudioExe);
        // The interactive token may inspect and run, but never edit the elevated task.
        string acl="O:BAG:BAD:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGX;;;"+sid+")";
        string oldCpu=cpu==null?null:cpu.Xml,oldLcd=lcd==null?null:lcd.Xml;
        bool wroteCpu=false,wroteLcd=false;
        try{
            root.RegisterTaskDefinition(TaskName(true),high,6,sid,null,InteractiveToken,acl);
            wroteCpu=true;
            root.RegisterTaskDefinition(TaskName(false),low,6,sid,null,InteractiveToken,acl);
            wroteLcd=true;
            if(!StartupEnabled())throw new IOException("计划任务回读校验失败");
        }catch{
            Action<bool,string> restore=(isCpu,xml)=>{
                if(xml==null)root.DeleteTask(TaskName(isCpu),0);
                else root.RegisterTask(TaskName(isCpu),xml,6,sid,null,InteractiveToken,acl);
            };
            if(wroteLcd)restore(false,oldLcd);
            if(wroteCpu)restore(true,oldCpu);
            throw;
        }
    }
    static int StartupCommand(string[] args){
        try{
            if(args.Length==1&&args[0]=="--startup-display"){
                // No editor, elevation or dialogs during logon.
                // The native process owns retries, the stop event and first-frame confirmation.
                if(Running("vk-lcd") && ActivePath()!="")return 0;
                using(var lcd=StartTool("vk-lcd","run \""+Entry+"\" --startup"))
                    return lcd.WaitForExit(500)?lcd.ExitCode:0;
            }
            if(args.Length==1&&args[0]=="--startup-status")return StartupEnabled()?0:1;
            if(args.Length!=2||(args[0]!="--startup-on"&&args[0]!="--startup-off"))return 2;
            ConfigureStartup(args[0]=="--startup-on",args[1]);
            return 0;
        }catch(Exception ex){
            if(args[0]=="--startup-on"||args[0]=="--startup-off")
                MessageBox.Show(ex.GetBaseException().Message,"VK Studio · 开机自启");
            return 3;
        }
    }
    void StartupMenu(ContextMenu menu){
        var item=new MenuItem{Header="开机自启 · 测温和屏幕显示",IsCheckable=true,IsEnabled=!isolated,
            ToolTip="当前账户登录时恢复上次发布的主题。更改此设置需管理员授权，登录时不弹窗。"};
        menu.Items.Add(item);
        menu.Items.Add(new Separator());
        if(isolated)return;
        try{
            item.IsChecked=StartupEnabled();
            if(!item.IsChecked){
                dynamic root=Scheduler().GetFolder(@"\");
                if(FindTask(root,true)!=null||FindTask(root,false)!=null){
                    item.Header="开机自启 · 点击修复或更新";
                    var remove=new MenuItem{Header="移除现有自启任务"};
                    remove.Click+=(s,e)=>Safe(()=>SetStartup(false));
                    menu.Items.Insert(1,remove);
                }
            }
        }
        catch(Exception ex){item.IsEnabled=false;item.Header="开机自启 · 无法读取计划任务";Status(ex.GetBaseException().Message,true);return;}
        item.Click+=(s,e)=>Safe(()=>SetStartup(item.IsChecked));
    }
    void SetStartup(bool enable){
            if(enable&&!File.Exists(Entry))throw new Exception("请先点「应用到屏幕」发布一次主题");
            try{
                using(var p=StartTool("VK-Studio",(enable?"--startup-on ":"--startup-off ")+StartupSid,true)){
                    p.WaitForExit();
                    if(p.ExitCode!=0||StartupEnabled()!=enable)throw new Exception("开机自启设置未生效，请重新检查计划任务");
                }
                Status(enable?"开机自启已开启 · 登录后自动测温并恢复已发布主题":"开机自启已关闭 · 当前显示和测温继续运行");
            }catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode==1223){
                Status("已取消授权，开机自启设置未更改");
            }
    }
}



