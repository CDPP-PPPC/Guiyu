using System.IO;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;
namespace Harbor;

public partial class Shell
{
    Forms.NotifyIcon? tray;
    bool quitting;
    string LoginFile=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"归屿本地托管-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(profile.Home)))[..10]+".lnk");
    void SetupBackground()
    {
        if(demo){StorageButton.Visibility=InboxButton.Visibility=TrayButton.Visibility=Visibility.Collapsed;return;}
        Closed+=(_,_)=>{if(tray!=null){tray.Visible=false;tray.Dispose();}};
        Closing+=(_,e)=>{
            if(!quitting&&monitor.Active&&!busy&&!polling&&tray!=null){e.Cancel=true;Hide();}
        };
    }
    void Front(){
        Show();WindowState=WindowState.Normal;Activate();
    }
    void EnsureTray()
    {
        if(tray!=null)return;
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开归屿",null,(_,_)=>Front());
        menu.Items.Add("打开收件箱",null,(_,_)=>Safe(()=>Reveal(settings.Source)));
        menu.Items.Add("暂停托管",null,(_,_)=>{Pause();Front();Notice("托管已暂停。");});
        menu.Items.Add("设置登录托管…",null,(_,_)=>{Front();Safe(Login);});
        menu.Items.Add("退出归屿",null,(_,_)=>{quitting=true;Pause();Close();if(IsVisible)quitting=false;});
        tray=new Forms.NotifyIcon {Icon=System.Drawing.SystemIcons.Application,Text="归屿  ·  双击打开",ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=(_,_)=>Front();
    }
    void Login(){
        if(File.Exists(LoginFile)){
            if(Confirm("取消登录托管","取消本版本的登录启动快捷方式。当前会话不受影响。"))File.Delete(LoginFile);
            return;
        }
        if(!monitor.Active||!customized){Notice("请先预览并开启托管，再设置登录托管。");return;}
        if(!Confirm("确认登录托管","仅在你的 Windows 启动文件夹创建当前版本的快捷方式。下次登录将在托盘运行，只处理启动后新增的文件。更改规则后需重新设置。可在此菜单取消。\n\n"+settings.Source+"\n"+RulesText(settings.Rules)))return;
        var exe=Environment.ProcessPath!;
        if(Path.GetFileNameWithoutExtension(exe)!="归屿")throw new IOException("请在正式的归屿程序中操作。");
        dynamic ws=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link=ws.CreateShortcut(LoginFile);
        link.TargetPath=exe;link.WorkingDirectory=AppContext.BaseDirectory;
        link.Arguments="--watch "+settings.Revision();link.Save();
        Notice("已设置登录托管。右键托盘图标可取消。");
    }
    internal async Task ResumeApproved(string revision)
    {
        if(!customized||settings.Revision()!=revision||!File.Exists(LoginFile)||engine.History().Any(x=>x.State is "Review" or "Pending")){
            Notice("配置已变化、授权无效或有待核对记录。请重新预览。");return;
        }
        EnsureTray();
        await Task.Run(()=>monitor.Start(settings));
        PauseButton.IsEnabled=true;WatchState.Text="●   托管运行中";Hide();
    }
    void TrayClick(object sender,RoutedEventArgs e)=>Safe(()=>{
        if(busy||polling){Notice("请等待当前操作完成。");return;}
        EnsureTray();
        if(!monitor.Active)tray!.ShowBalloonTip(2500,"归屿已收起","当前未开启托管，双击托盘图标可返回。",Forms.ToolTipIcon.Info);
        Hide();
    });
    void InboxClick(object s,RoutedEventArgs e)=>Safe(()=>Reveal(Clean(Source.Text)));
    void StorageClick(object s,RoutedEventArgs e)=>Safe(()=>{
        if(demo||busy||polling){Notice("请在本轮检查完成后再选位置。");return;}
        if(monitor.Active){ Pause();Notice("切换位置前已暂停托管。"); }
        var root=Pick("选择存储盘或总目录，例如 D:\\ 或 D:\\我的资料。将识别其下的编号目录");
        if(root==null)return;
        var proposal=StorageSpace.Propose(root,false);
        var cfg=proposal.Config;
        var old=customized?"\n\n原收件位置  "+settings.Source+"\n原编号规则\n"+RulesText(settings.Rules):"";
        if(Guard.Under(cfg.Source,profile.Home)||cfg.Rules.Any(r=>Guard.Under(r.Folder,profile.Home)))throw new IOException("不能选择归屿的本地数据目录。");
        if(!Confirm("使用这个位置","只在选定位置建立或复用「归屿收件箱」。以后把新文件保存到此处，无需跨盘搬移。\n\n收件箱  "+cfg.Source+
            "\n\n确认后替换现有编号规则，已有文件不迁移。保留额外的只读映射。可按 01-02-报告.docx 匹配已有的子目录。\n\n"+
            RulesText(cfg.Rules)+"\n"+string.Join("\n",proposal.Warnings)+old))return;
        var create=Confirm("允许补建子目录","已存在的子目录会按编号匹配。缺少编号时是否自动补建？\n\n例如 01-05-报告.docx 将在 01 目录下新建名为 05 的子目录。相同编号存在多个时不移动。\n\n点「仅用已有目录」不会自动添加缺少的子层。","仅用已有目录");
        if(polling){Notice("请在本轮检查完成后再选位置。");return;}
        Pause();
        proposal=proposal with{Config=cfg with{Maps=settings.Maps,CreateBranches=create}};
        proposal.Accept(profile);
        customized=true;settings=proposal.Config;Source.Text=settings.Source;InvalidatePlans();
        Notice("已记住收件箱。点「打开收件箱」可固定到快速访问。先预览，再选择「整理并开启托管」。");
    });
}
