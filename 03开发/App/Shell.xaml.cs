using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;
using System.Windows.Threading;
using System.Windows.Input;
using Microsoft.Win32;
using System.Diagnostics;

namespace Harbor;

public sealed class App : Application
{
    [STAThread]
    public static void Main()
    {
        var app=new App();
        try
        {
            using var profile=new Profile(Path.Combine(AppContext.BaseDirectory,"本地数据"));
            app.Run(new Shell(profile));
        }
        catch(Exception e)
        {
            MessageBox.Show("无法启动。请确认程序目录可写、未重复启动，且本地记录完整。\n\n"+e.Message,"归屿",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}
public partial class Shell : Window
{
    readonly Profile profile;
    readonly Engine engine;
    readonly MonitorLoop monitor;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1.5)};
    readonly string[] headers=["整理预览","编号规则","文件分区","归档记录","我的文件"];
    readonly string[] intro=[
        "可按文件名筛选，按 Ctrl 或 Shift 多选。没编号的文件也能批量指定分类。",
        "每级两位，例如 01-02。完整编号的手动规则优先。",
        "点分区查看原文件。搜索包含子目录，查重只列结果，不删除文件。",
        "可撤销单项或整批。撤销保留同一文件的新内容，托管会跳过它。","浏览与整理本机文件"];
    Settings settings;
    bool busy,ready,hasPreview,polling,customized;
    int page;
    List<Plan> plans=[];
    List<Rule> draft=[];
    List<string> errors=[];
    CancellationTokenSource? cancellation;
    readonly bool demo;
    static string Clean(string path)=>Path.TrimEndingDirectorySeparator(path.Trim().Trim('"'));
    static string Suggest(string source)
    {
        try
        {
            if(Guard.Syntax(source)==null && Path.GetDirectoryName(source) is string parent)
                return Path.Combine(parent,"归屿归档");
        }
        catch{}
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"归屿归档");
    }
    public Shell(Profile profile,bool demo=false)
    {
        this.demo=demo;
        this.profile=profile;
        engine=new(profile);
        monitor=new(engine);
        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        var loaded=profile.Load();
        var desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        customized=loaded is { Source.Length:>0 };
        settings=customized?loaded!:new(desktop,Settings.Defaults(Suggest(desktop)),loaded?.Maps??[]);
        Source.Text=settings.Source;
        if(demo)
        {
            Title="归屿  ·  独立样例";
            SampleButton.Content="退出样例"; DesktopButton.Visibility=DownloadsButton.Visibility=Visibility.Collapsed; Source.IsReadOnly=true; BrowseButton.Visibility=Visibility.Collapsed;
        }
        string[] icons=["\uE8B7","\uE8FD","\uE721","\uE81C","\uE8F1"];
        for(int i=0;i<5;i++)
        {
            int index=i;
            var box=new StackPanel{Orientation=Orientation.Horizontal};
            box.Children.Add(new TextBlock{Text=icons[i],FontFamily=new FontFamily("Segoe MDL2 Assets"),VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,13,0),FontSize=17});
            box.Children.Add(new TextBlock{Text=headers[i]});
            var button=new Button{Content=box,Style=(Style)FindResource("Nav")};
            System.Windows.Automation.AutomationProperties.SetName(button,headers[i]); System.Windows.Automation.AutomationProperties.SetAutomationId(button,"Page"+i);
            button.Click+=(_,_)=>Safe(()=>Navigate(index));if(i==4)NavBar.Children.Insert(0,button);else NavBar.Children.Add(button);
        }
        Columns(RuleGrid,("编号","Code",108),("分类","Title",130),("状态","EnabledLabel",70),("目标文件夹","Folder",0));
        Columns(LogGrid,("时间","When",134),("操作","Action",64),("结果","Result",92),("文件名","Name",0),("操作去向","Target",0),("批次","BatchText",98));
        Columns(FileGrid,("组别","Group",85),("文件名","Name",0),("大小 / 字节","Size",112),("修改时间","Modified",155),("实际路径","FullPath",0));
        ready=true;
        Navigate(4);InvalidatePlans();
        Notice(demo?"此窗口单独保存样例规则和历史。":"文件保存在本机。系统项与只读文件会显示保护标记。");
        SetupBackground();
        Loaded+=async(_,_)=>{
            await Work(async()=>{
                var recovered=await Task.Run(engine.Recover);
                if(recovered.Count>0){Navigate(3);Report(recovered,"重启核对");}
                else if(demo)await ScanCurrent();
                else if(Environment.GetCommandLineArgs() is [_, "--watch",var revision])await ResumeApproved(revision);
            });
            if(demo&&page==4)await OpenDesk(settings.Source,true);
            timer.Start();
        };
        timer.Tick+=async(_,_)=>await Tick();
        Closing+=(_,e)=>{
            if(e.Cancel)return;
            monitor.Pause();cancellation?.Cancel();
            if(busy||polling){e.Cancel=true;Notice("正在结束操作，完成后请再关闭窗口。");return;}
            timer.Stop();
        };
    }
    static void Columns(DataGrid table,params (string Title,string Key,int Width)[] cols)
    {
        foreach(var (title,key,width) in cols)
        {
            var style=new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(MarginProperty,new Thickness(10,0,6,0)));
            style.Setters.Add(new Setter(VerticalAlignmentProperty,VerticalAlignment.Center));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(ToolTipProperty,new Binding(key)));
            table.Columns.Add(new DataGridTextColumn{Header=title,Binding=new Binding(key),ElementStyle=style,
                Width=width>0?new(width):new(1,DataGridLengthUnitType.Star),MinWidth=width>0?width:110});
        }
    }
    void Notice(string text)=>StatusLine.Text=text;
    void Fail(Exception ex)
    {
        Pause();
        Notice("操作已停止 · "+Guard.Describe(ex));
        MessageBox.Show(this,Guard.Describe(ex)+"\n\n请核对设置和记录后重试。","归屿 · 未完成",MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    void Safe(Action action){try{action();}catch(Exception ex){Fail(ex);}}
    async Task Work(Func<Task> action,bool cancel=false)
    {
        if(busy)return;
        busy=true;DeskPick.IsEnabled=Pins.IsEnabled=StorageButton.IsEnabled=TrayButton.IsEnabled=Pages.IsEnabled=SampleButton.IsEnabled=NavBar.IsEnabled=false;
        if(cancel){CancelButton.Content="停止扫描";cancellation=new();CancelButton.Visibility=Visibility.Visible;}
        try
        {
            while(polling)await Task.Delay(50);
            await action();
        }
        catch(OperationCanceledException){Notice("扫描已停止。");}
        catch(Exception ex){Fail(ex);}
        finally
        {
            busy=false;DeskPick.IsEnabled=Pins.IsEnabled=StorageButton.IsEnabled=TrayButton.IsEnabled=Pages.IsEnabled=SampleButton.IsEnabled=NavBar.IsEnabled=true;
            CancelButton.Visibility=Visibility.Collapsed;cancellation?.Dispose();cancellation=null;
        }
    }
    void CancelClick(object sender,RoutedEventArgs e)=>cancellation?.Cancel();
    bool Confirm(string title,string message,string negative="取消")
    {
        var dialog=new Window{Owner=this,Title=title,Width=580,SizeToContent=SizeToContent.Height,MaxHeight=560,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,FontFamily=FontFamily,
            FontSize=14,Background=Brushes.White,ShowInTaskbar=false};
        var dock=new DockPanel{Margin=new(24)};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,20,0,0)};
        var no=new Button{Content=negative,Style=(Style)FindResource(typeof(Button)),IsCancel=true};
        var yes=new Button{Content=title,Style=(Style)FindResource("Primary")};
        yes.Click+=(_,_)=>dialog.DialogResult=true;
        buttons.Children.Add(no);buttons.Children.Add(yes);DockPanel.SetDock(buttons,Dock.Bottom);dock.Children.Add(buttons);
        dock.Children.Add(new ScrollViewer{MaxHeight=380,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Content=new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,LineHeight=24,Foreground=Foreground}});
        dialog.Content=dock;
        return dialog.ShowDialog()==true;
    }
    static string RulesText(Rule[] rs)=>rs.Length==0?"（无规则）":string.Join("\n",rs.Select(r=>$"{r.Code}  {r.Title}  {(r.Enabled?"→":"已停用")}  {r.Folder}"));
    void Navigate(int next)
    {
        if(next==page&&Heading.Text.Length>0)return;
        if(page==1&&next!=1&&!draft.SequenceEqual(settings.Rules)&&!Confirm("放弃草稿","尚未确认列表里的变更。离开将放弃这些修改。"))return;
        page=next;
        Heading.Text=headers[next]+(demo?"   /   样例":""); Intro.Text=intro[next];
        for(int i=0;i<5;i++)
        {
            Pages.Children[i].Visibility=i==next?Visibility.Visible:Visibility.Collapsed;
            var nav=(Button)NavBar.Children[(i+1)%5];
            nav.Background=i==next?new SolidColorBrush(Color.FromRgb(229,226,255)):Brushes.Transparent;
            nav.Foreground=i==next?new SolidColorBrush(Color.FromRgb(83,66,198)):new SolidColorBrush(Color.FromRgb(73,82,110));
            nav.FontWeight=i==next?FontWeights.DemiBold:FontWeights.Normal;
        }
        DeskLayout();
        if(next==4)
        {
            if(demo&&currentFolder==null&&!IsLoaded)return;
            else if(currentFolder!=null)Dispatcher.InvokeAsync(async()=>await OpenDesk(currentFolder,false));
        }
        if(next==1){if(monitor.Active)Pause();draft=[..settings.Rules];RefreshRules();}
        if(next==2)LoadScope();
        if(next==3)LoadHistory();
    }
    void Pause()
    {
        monitor.Pause();PauseButton.IsEnabled=false;WatchState.Text="○   托管已暂停";
    }
    void PauseClick(object sender,RoutedEventArgs e){Pause();Notice("已停止后续托管。已完成的归档可在记录中撤销。");}
    async Task Tick()
    {
        if(!monitor.Active||busy||polling)return;
        polling=true;
        try
        {
            var current=settings;
            var r=await Task.Run(()=>monitor.Poll(current));
            if(r.Count==0&&monitor.LatestIssue!=null)Notice(monitor.LatestIssue);
            if(r.Count>0)
            {
                if(page==3)LoadHistory();
                InvalidatePlans();
                Report(r,"自动归档",false);
            }
        }
        catch(Exception ex){Fail(ex);}
        finally{polling=false;}
    }
    void Report(List<Entry> results,string title,bool details=true)
    {
        var fails=results.Where(x=>x.State!="Done").ToList();
        var summary=$"{title}  ·  成功 {results.Count-fails.Count} 项，未完成 {fails.Count} 项。";
        Notice(summary+(fails.Count==0?" 可在「归档记录」核对。":fails[0].Name+" · "+fails[0].Message));
        if(fails.Count>0&&details)
        {
            var box=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Text=summary+"\n\n"+string.Join("\n\n",results.Select(x=>$"{x.Name}   {x.Result} · {x.Message}\n{x.Source}\n→ {x.Target}"))};
            Info(title,box);
        }
    }
    void Info(string title,Control content)
    {
        content.Margin=new(16);
        new Window{Title=title,Owner=this,Content=content,Width=680,Height=420,FontFamily=FontFamily,FontSize=14,
           WindowStartupLocation=WindowStartupLocation.CenterOwner}.ShowDialog();
    }
    string? Pick(string title)
    {
        var pick=new OpenFolderDialog{Title=title,Multiselect=false};
        return pick.ShowDialog(this)==true?Clean(pick.FolderName):null;
    }
    void SourceClick(object s,RoutedEventArgs e)=>Safe(()=>Source.Text=Pick("选择需要预览的目录")??Source.Text);
    void DesktopClick(object s,RoutedEventArgs e)=>Source.Text=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    void DownloadsClick(object s,RoutedEventArgs e)=>Safe(()=>{
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
        Source.Text=Directory.Exists(path)?path:Pick("选择实际下载目录")??Source.Text;
    });
    void SourceChanged(object s,TextChangedEventArgs e)
    {
        if(!ready)return;
        if(monitor.Active)Pause();
        if(!customized)settings=settings with {Rules=Settings.Defaults(Suggest(Clean(Source.Text)))};
        InvalidatePlans();
        Notice("来源已变更，请重新预览。确认整理或规则后才会保存来源。");
    }
    void InvalidatePlans()
    {
        plans=[];hasPreview=false;
        RuleHint.Text=settings.Rules.Length==0?"尚无规则，点「编号设置」添加":string.Join("     ",settings.Rules.Where(x=>x.Enabled).Select(x=>x.Code+" "+x.Title));
        if(RuleHint.Text.Length==0)RuleHint.Text="所有规则都已停用";
        RuleHint.ToolTip=RulesText(settings.Rules);ShowPlans();
    }
    void ShowPlans()
    {
        string filter=new[]{"","Ready","Conflict","Keep","Skip"}[Math.Max(0,FilterBox.SelectedIndex)];
        var rows=PreviewScope.Visible(plans,filter,QuickFind.Text);
        PreviewGrid.ItemsSource=rows;
        int Count(string key)=>rows.Count(p=>p.Status==key);
        Counts.Text=hasPreview?$"可归档 {Count("Ready")}    需确认 {Count("Conflict")}    原样 {Count("Keep")}    跳过 {Count("Skip")}":"预览不会新建目标目录";
        Empty.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        EmptyTitle.Text=!hasPreview?"先看看文件会去哪儿":"这里没有匹配的文件";
        EmptyHint.Text=!hasPreview?"选择一个来源，再点「开始预览」。此时不会移动文件。":"更换筛选条件，或在来源目录新增文件后重新预览。";
        UpdateActions();
    }
    bool Filtered=>FilterBox.SelectedIndex>0||!string.IsNullOrWhiteSpace(QuickFind.Text);
    Plan[] Selected()=>PreviewGrid.SelectedItems.Cast<Plan>().ToArray();
    Plan[] Moving()=>PreviewScope.ToMove(PreviewGrid.Items.Cast<Plan>(),Selected());
    void UpdateActions()
    {
        if(!ready)return;
        var chosen=Selected();
        int count=Moving().Length;
        OneButton.Content=(chosen.Length>0?"整理选中":Filtered?"整理筛选结果":"整理全部")+$"（{count}）";
        OneButton.IsEnabled=hasPreview&&count>0;
        AutoButton.IsEnabled=hasPreview&&!Filtered&&chosen.Length==0&&settings.Rules.Any(r=>r.Enabled);
        AutoButton.ToolTip="清空筛选和选择后，可对整个来源开启托管。";
        SelectShown.Content=chosen.Length>0?"取消选择":"全选可见";
        SelectShown.IsEnabled=hasPreview&&PreviewGrid.Items.Count>0;
        ManualButton.IsEnabled=chosen.Any(p=>p.Status!="Skip");
        OriginalBtn.IsEnabled=chosen.Length==1;
    }
    void FilterChanged(object s,SelectionChangedEventArgs e){if(ready)RefreshFilter();}
    void QueryChanged(object s,TextChangedEventArgs e){if(ready)RefreshFilter();}
    void RefreshFilter(){
        ShowPlans();
        if(hasPreview)Notice(Filtered?$"当前显示 {PreviewGrid.Items.Count} / {plans.Count} 项。隐藏项不会移动。清空筛选后可开启托管。":"已显示全部。选中行可限制范围，或为旧文件指定分类。");
    }
    void ClearQuery(object s,RoutedEventArgs e){ QuickFind.Clear();FilterBox.SelectedIndex=0; }
    void SelectShownClick(object s,RoutedEventArgs e){
        if(PreviewGrid.SelectedItems.Count>0)PreviewGrid.UnselectAll();
        else PreviewGrid.SelectAll();
    }
    void SelectedPlan(object s,SelectionChangedEventArgs e)
    {
        if(!ready)return;
        UpdateActions();
        var a=Selected();
        if(a.Length==1)Notice($"{a[0].Source}   →   {a[0].Target??"原处"}   ·   {a[0].Reason}");
        else if(a.Length>1)Notice($"选中 {a.Length} 项，其中 {Moving().Length} 项可直接整理。可先批量指定分类，不改变文件名。");
        else if(hasPreview)Notice("未选择文件，按当前显示范围整理。");
    }
    void LimitDemo(string path)
    {
        if(demo&&!Guard.Under(path,Path.GetDirectoryName(profile.Home)!))
            throw new IOException("样例窗口只处理自己的虚构资料。请退出样例后配置其他位置。");
    }
    Settings Current()
    {
        LimitDemo(Clean(Source.Text));
        foreach(var rule in settings.Rules.Where(x=>x.Enabled))LimitDemo(rule.Folder);
        return settings with {Source=Clean(Source.Text)};
    }
    async Task ScanCurrent()
    {
        if(monitor.Active)Pause();
        InvalidatePlans();
        var snapshot=Current();
        Notice("正在检查来源、规则和同名文件…");
        plans=await Task.Run(()=>engine.Scan(snapshot));
        QuickFind.Clear();hasPreview=true;FilterBox.SelectedIndex=0;ShowPlans();
        Notice(settings.FollowTree?"已启用多级编号。01-02-笔记.txt 会依次匹配 01 和 02。"+(settings.CreateBranches?"缺少子目录时按编号补建。":"只匹配已有子目录。"):"预览完成。只整理当前范围内可归档的文件。可选中多行指定分类。");
    }
    async void PreviewClick(object s,RoutedEventArgs e)=>await Work(ScanCurrent);
    async void OnceClick(object s,RoutedEventArgs e)=>await Work(()=>Execute(false));
    async void AutoClick(object s,RoutedEventArgs e)=>await Work(()=>Execute(true));
    async Task Execute(bool auto)
    {
        if(!hasPreview)return;
        var snapshot=Current();
        if(auto&&(Filtered||Selected().Length>0)){Notice("请清空选择和筛选，再开启整个来源的托管。");return;}
        var selected=Moving();
        if(!auto&&selected.Length==0){Notice("当前范围没有可整理的文件。");return;}
        var scope=Selected().Length>0?"选中范围":Filtered?"当前筛选":"所有可归档文件";
        var wording=auto?"随后托管这个目录中新出现的文件，连续两轮稳定后按以下规则自动归档。暂停或退出即停止。":"本次结束后不会继续托管。";
        if(snapshot.Rules.Any(rule=>rule.Enabled&&!Guard.Same(rule.Folder[..3],snapshot.Source[..3])))
            wording+="\n含跨盘目标。先复制并校验，再移除来源。副本继承目标目录权限。";
        if(!Confirm(auto?"整理并开启托管":"确认本次整理",
            $"来源   {snapshot.Source}\n{scope}，本次只移动以下 {selected.Length} 项，未列出的文件不动。同名不覆盖。\n{wording}\n{(snapshot.FollowTree?(snapshot.CreateBranches?"多级编号已启用，缺少的子目录会按编号补建。":"多级编号已启用，仅匹配现有子目录。"):"")}\n{RulesText(snapshot.Rules)}\n\n"+
            string.Join("\n",selected.Select(x=>$"{x.Name} → {x.Destination}"))))return;
        profile.Store(snapshot);settings=snapshot;customized=true;
        Notice("正在归档并逐项记录结果…");InvalidatePlans();
        var (stop,progress)=BeginTransfer();var r=await Task.Run(()=>engine.Execute(snapshot,selected,stop:stop,progress:progress));if(stop.IsCancellationRequested){Navigate(3);Report(r,"已停止后续整理");return;}
        if(auto)
        {
            if(!demo)EnsureTray();
            await Task.Run(()=>monitor.Start(snapshot));
            PauseButton.IsEnabled=true;WatchState.Text="●   托管运行中";
        }
        Navigate(3);Report(r,auto?"托管已开启":"本次整理");
        if(auto&&!demo)Notice($"已移动 {r.Count(x=>x.State=="Done")} 项，{r.Count(x=>x.State!="Done")} 项未完成。托管中关闭窗口会收起，右键托盘可退出或设置登录托管。");
    }
    void ManualClick(object s,RoutedEventArgs e)=>Safe(()=>{
        var chosen=Selected().Where(p=>p.Status!="Skip").ToArray();
        if(chosen.Length==0)return;
        var plan=chosen[0];
        var rules=settings.Rules.Where(x=>x.Enabled).ToArray();
        if(rules.Length==0){Notice("请先添加并启用一个编号。");return;}
        var box=new ComboBox{ItemsSource=rules,SelectedIndex=0,Margin=new(18),Padding=new(8)};
        var window=new Window{Title=chosen.Length==1?$"为 {plan.Name} 指定分类":$"为 {chosen.Length} 个文件指定分类",Width=600,Height=180,Owner=this,
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var button=new Button{Content="更新预览",HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,0,18,0),Style=(Style)FindResource("Primary")};
        button.Click+=(_,_)=>window.DialogResult=true;
        window.Content=new StackPanel{Children={box,button}};
        if(window.ShowDialog()!=true||box.SelectedItem is not Rule rule)return;
        var config=Current();
        var targets=chosen.ToHashSet();
        var updated=plans.Select(p=>targets.Contains(p)?engine.Preview(config,p.Source,rule.Code):p).ToList();
        var changed=plans.Select((p,i)=>(p,i)).Where(pair=>targets.Contains(pair.p)).Select(pair=>updated[pair.i]).ToArray();
        plans=updated;
        QuickFind.Clear();FilterBox.SelectedIndex=0;ShowPlans();
        PreviewGrid.SetSelection(changed);
        PreviewGrid.ScrollIntoView(changed[0]);
        Notice($"已为 {changed.Length} 项指定「{rule.Title}」，仍在预览。{Moving().Length} 项可整理，冲突与跳过项保留原处。");
    });
    void RulesClick(object s,RoutedEventArgs e)=>Navigate(1);
    void RefreshRules()
    {
        RuleGrid.ItemsSource=null;RuleGrid.ItemsSource=draft;NewRuleClick(this,new());
        Notice("可从默认规则开始，或清空后自己添加。确认前不保存。");
    }
    void NewRuleClick(object s,RoutedEventArgs e)
    {
        RuleGrid.SelectedIndex=-1;Code.Text=Category.Text=Destination.Text="";Enabled.IsChecked=true;ApplyRule.Content="加入列表";
    }
    void EditRule(object s,SelectionChangedEventArgs e)
    {
        if(RuleGrid.SelectedItem is not Rule rule)return;
        Code.Text=rule.Code;Category.Text=rule.Title;Destination.Text=rule.Folder;Enabled.IsChecked=rule.Enabled;
        ApplyRule.Content="更新此行";
    }
    void TargetClick(object s,RoutedEventArgs e)=>Safe(()=>Destination.Text=Pick("选择此编号的目标目录")??Destination.Text);
    void ApplyClick(object s,RoutedEventArgs e)=>Safe(()=>{
        var copy=draft.ToList();var rule=new Rule(Code.Text.Trim(),Category.Text.Trim(),Clean(Destination.Text),Enabled.IsChecked==true);
        if(RuleGrid.SelectedIndex is int i&&i>=0)copy[i]=rule;else copy.Add(rule);
        Guard.Check(Current() with {Rules=copy.ToArray()});draft=copy;RefreshRules();
    });
    void DeleteRuleClick(object s,RoutedEventArgs e)
    {
        if(RuleGrid.SelectedItem is Rule rule){draft.Remove(rule);RefreshRules();}
    }
    void ClearRulesClick(object s,RoutedEventArgs e){draft.Clear();RefreshRules();}
    void DefaultClick(object s,RoutedEventArgs e)=>Safe(()=>{
        if(Pick("选择整理根目录，四个默认分类会建在它下面") is not string path)return;
        draft=[..Settings.Defaults(path)];RefreshRules();
    });
    void DiscardClick(object s,RoutedEventArgs e){draft=[..settings.Rules];Navigate(0);}
    void SaveRulesClick(object s,RoutedEventArgs e)=>Safe(()=>{
        if(monitor.Active)Pause();
        if(polling){Notice("正在完成最后一次检查，请稍后再次确认。");return;}
        var updated=Current() with {Rules=draft.ToArray()};
        foreach(var rule in updated.Rules.Where(x=>x.Enabled))LimitDemo(rule.Folder);
        Guard.Check(updated);
        if((Code.Text.Length>0||Category.Text.Length>0||Destination.Text.Length>0)&&
            !draft.Contains(new Rule(Code.Text.Trim(),Category.Text.Trim(),Clean(Destination.Text),Enabled.IsChecked==true)))
        {Notice("编辑框中的内容尚未加入列表，请先点击「加入列表」或「更新此行」。");return;}
        if(!Confirm("保存规则",$"来源   {updated.Source}\n只影响以后整理的文件。原目录及已有内容保持不变。\n\n原规则\n{RulesText(settings.Rules)}\n\n新规则\n{RulesText(updated.Rules)}"))return;
        profile.Store(updated);settings=updated;customized=true;
        Navigate(0);InvalidatePlans();Notice("规则已保存。请重新预览后再整理。");
    });
    IEnumerable<string> Places()=>customized?settings.Places():settings.Maps;
    bool loading;
    void LoadScope(string? chosen=null)
    {
        loading=true;
        Scope.Items.Clear();Tiles.Children.Clear();
        var places=Places().ToList();
        Scope.Items.Add("全部已添加位置");
        foreach(var path in places)
        {
            Scope.Items.Add(path);
            var rule=settings.Rules.FirstOrDefault(r=>r.Enabled&&Guard.Same(r.Folder,path));
            string label=Guard.Same(path,settings.Source)?"来源":rule==null?Path.GetFileName(path):rule.Code+" "+rule.Title;
            var b=new Button{Content=label,ToolTip=path,MaxWidth=160,Padding=new(10,5,10,5),Margin=new(0,4,6,0),Background=new SolidColorBrush(Color.FromRgb(238,248,246))};
            b.Click+=async(_,_)=>{Scope.SelectedItem=path;await Search(false);};
            Tiles.Children.Add(b);
        }
        Scope.SelectedIndex=chosen==null?0:places.FindIndex(x=>Guard.Same(x,chosen))+1;
        loading=false;ScopeChanged(this,null!);
    }
    string[] Roots()=>Scope.SelectedIndex<=0?Places().ToArray():[(string)Scope.SelectedItem];
    void ScopeChanged(object s,SelectionChangedEventArgs e)
    {
        if(!ready||loading)return;
        Range.Text="范围  ·  "+string.Join("    /    ",Roots());
        FileGrid.ItemsSource=null;errors=[];ResultHint.Text="选择分区或点击搜索。默认包含来源、启用的归档目标与映射。";
    }
    void SaveMaps(string[] maps)
    {
        var update=settings with {Maps=maps};
        // A mapping cannot silently grant a different source for a pending preview.
        profile.StoreMappings(maps);settings=update;
    }
    void AddMapClick(object s,RoutedEventArgs e)=>Safe(()=>{
        if(Pick("添加只读文件分区") is not string folder)return;
        LimitDemo(folder);
        if(Guard.Unsafe(folder) is string bad)throw new IOException(bad);
        if(Places().Any(x=>Guard.Same(x,folder))){Notice("此位置已包含在范围内。");return;}
        SaveMaps([..settings.Maps,folder]);DrawPins();LoadScope(folder);Notice("已添加分区，点击搜索可刷新。");
    });
    void RemoveMapClick(object s,RoutedEventArgs e)=>Safe(()=>{
        if(Scope.SelectedItem is not string path||!settings.Maps.Contains(path))
        {Notice("请在范围列表选中单独添加的映射。来源与编号目录请到对应页面修改。");return;}
        SaveMaps(settings.Maps.Where(x=>x!=path).ToArray());DrawPins();LoadScope();Notice("映射已移除，原件仍在原目录。");
    });
    void ShowMap(object s,RoutedEventArgs e)=>Safe(()=>{
        if(Scope.SelectedIndex<=0){Notice("请先选中一个具体目录。");return;} Reveal((string)Scope.SelectedItem);
    });
    sealed record Found(string Group,string Name,long Size,string Modified,string FullPath);
    async Task Search(bool duplicates)=>await Work(async()=>{
        var token=cancellation!.Token;var roots=Roots();
        if(roots.Length==0){Notice("请先添加只读映射，或确认来源与归档规则。");return;}
        var name=NameFilter.Text;var type=TypeFilter.Text;var path=PathFilter.Text;
        FileGrid.ItemsSource=null;errors=[];
        Notice(duplicates?"正在对筛选结果按大小和 SHA-256 比对…":"正在检索所选范围的文件…");
        var r=await Task.Run(()=>{
            var scan=Catalog.Scan(roots,token);
            var subset=new Listing(Catalog.Filter(scan.Files,name,type,path).ToList(),scan.Errors);
            var hits=duplicates?Catalog.FindCopies(subset,token):subset.Files.Select(f=>new Duplicate("—",f)).ToList();
            return (rows:hits.Select(x=>new Found(x.Group,Path.GetFileName(x.File.FullPath),x.File.Size,x.File.Modified.ToString("yyyy-MM-dd HH:mm:ss"),x.File.FullPath)).ToList(),scan.Errors);
        });
        errors=r.Errors;FileGrid.ItemsSource=r.rows;
        ResultHint.Text=(duplicates?$"{r.rows.Select(x=>x.Group).Distinct().Count()} 组重复，共 ":"匹配 ")+r.rows.Count+" 项  ·  跳过 "+errors.Count+" 项";
        Notice(errors.Count==0?"检索完成。双击结果可在资源管理器中定位。":"部分目录或文件无法读取。点「查看跳过的路径」了解详情。");
    },true);
    async void SearchClick(object s,RoutedEventArgs e)=>await Search(false);
    async void DuplicatesClick(object s,RoutedEventArgs e)=>await Search(true);
    async void SearchKey(object s,KeyEventArgs e){if(e.Key==Key.Enter)await Search(false);}
    void ErrorsClick(object s,RoutedEventArgs e)=>Info("跳过的路径",new TextBox{Text=errors.Count>0?string.Join("\n\n",errors):"没有跳过记录。",IsReadOnly=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=TextWrapping.Wrap});
    void Reveal(string path)
    {
        LimitDemo(path);
        if(Guard.Unsafe(path) is string issue)throw new IOException(issue);
        var args=(Directory.Exists(path)?"":"/select,")+"\""+path+"\"";
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),args){UseShellExecute=false});
    }
    void ShowFile(object s,RoutedEventArgs e)=>Safe(()=>{if(FileGrid.SelectedItem is Found f)Reveal(f.FullPath);else Notice("请先选中文件。");});
    void ShowOriginal(object s,RoutedEventArgs e)=>Safe(()=>{if(PreviewGrid.SelectedItem is Plan p)Reveal(p.Source);else Notice("请先选中一项。");});
    record LogRow(Entry Entry)
    {
        public string When=>Entry.Time.ToString("MM-dd HH:mm:ss");
        public string Name=>Entry.Name;
        public string Action=>Entry.Action;
        public string Result=>Entry.Result;
        public string BatchText=>Entry.BatchText;
        public string Target=>Entry.Target;
    }
    void LoadHistory()
    {
        var rows=engine.History().Select(x=>new LogRow(x)).ToList();
        LogGrid.ItemsSource=rows;Detail.Text=rows.Count==0?"还没有文件操作记录。":"选中一项可查看原位置和去向。";
        if(rows.Count>0)LogGrid.SelectedIndex=0;
    }
    void LogChanged(object s,SelectionChangedEventArgs e)
    {
        if(LogGrid.SelectedItem is LogRow row)
        {
            var x=row.Entry;Detail.Text=$"{x.Time:G}    {x.Action}  ·  {x.Result}    {x.Message}\n原位置    {x.Source}\n去    向    {x.Target}";
        }
    }
    void ShowArchived(object s,RoutedEventArgs e)=>Safe(()=>{
        if(LogGrid.SelectedItem is LogRow row)
        {
            var x=row.Entry;
            var latest=engine.History().FirstOrDefault(y=>y.Identity==x.Identity&&y.State=="Done");
            Reveal(latest?.Target??x.Source);
        }
    });
    void RefreshLog(object s,RoutedEventArgs e)=>Safe(LoadHistory);
    async void RecoverClick(object s,RoutedEventArgs e)=>await Work(async()=>{
        var results=await Task.Run(engine.Recover);LoadHistory();Report(results,"核对中断记录");
    });
    async Task Undo(bool batch)=>await Work(async()=>{
        if(LogGrid.SelectedItem is not LogRow row){Notice("请先选择一条成功归档的记录。");return;}
        var record=row.Entry;
        if(record.State!="Done"||record.Kind=="Undo"){Notice("请选择成功的归档、改名或移动记录。");return;}
        var affected=engine.History().Where(x=>x.State=="Done"&&x.Kind!="Undo"&&(batch?x.Batch==record.Batch:x.Id==record.Id)).ToArray();
        if(!Confirm(batch?"确认撤销这批":"确认撤销",$"将核对 {affected.Length} 个文件，移回原位并保留最新内容。遇到占用或身份改变时跳过。\n\n"+string.Join("\n",affected.Select(x=>$"{x.Name} → {x.Source}"))))return;
        var (stop,progress)=BeginTransfer();var results=await Task.Run(()=>engine.Undo(record.Id,batch,stop,progress));InvalidatePlans();LoadHistory();Report(results,stop.IsCancellationRequested?"已停止后续撤销":"撤销");
    });
    async void UndoClick(object s,RoutedEventArgs e)=>await Undo(false);
    async void BatchClick(object s,RoutedEventArgs e)=>await Undo(true);
    void SampleClick(object s,RoutedEventArgs e)=>Safe(()=>{
        if(demo){Close();return;}
        if(monitor.Active){Pause();Notice("进入样例前已暂停托管。");}
        var root=Path.Combine(profile.Home,"样例",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..5]);
        if(Guard.Inspect(root,true) is string issue)throw new IOException(issue);
        using var sample=new Profile(Path.Combine(root,"记录"));
        var src=Directory.CreateDirectory(Path.Combine(root,"收件箱")).FullName;
        var rules=Settings.Defaults(Path.Combine(root,"分类"));
        Directory.CreateDirectory(rules[1].Folder);
        File.WriteAllText(Path.Combine(rules[1].Folder,"02-项目周报.txt"),"上次保留的内容");
        foreach(string name in new[]{"01-课堂笔记.txt","02-项目周报.txt","03-调研清单.txt","04-旅行备忘.txt","01月账单.txt","灵感草稿.txt","01-传输.part"})
            File.WriteAllText(Path.Combine(src,name),name.StartsWith("01-课")||name.StartsWith("灵感")?"这是一对相同的样例。":"虚构文件 "+name);
        Directory.CreateDirectory(Path.Combine(src,"我的资料"));
        var example=Path.Combine(src,"系统示例.sys");
        File.WriteAllText(example,"仅用于保护标记练习的文本，不是真实系统文件。");
        File.SetAttributes(example,FileAttributes.System);
        sample.Store(new Settings(src,rules,[]));
        new Shell(sample,true){Owner=this}.ShowDialog();
        Notice("已退出独立样例。日常配置未变，样例可在「本地数据」下查看。");
    });
}





