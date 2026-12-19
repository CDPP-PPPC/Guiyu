using Harbor;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

static class Runner
{
    static Shell w=null!;
    static string output="";
    static T Get<T>(string name) where T:FrameworkElement=>(T)w.FindName(name);
    static string Text(string name)=>Get<TextBlock>(name).Text;
    static IEnumerable<DependencyObject> Tree(DependencyObject element)
    {
        yield return element;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)
            foreach(var child in Tree(VisualTreeHelper.GetChild(element,i)))yield return child;
    }
    static Button ButtonIn(Window owner,string label)=>Tree(owner).OfType<Button>().First(b=>
        b.IsVisible&&((string?)b.Content?.ToString()==label||AutomationProperties.GetName(b)==label));
    static void Press(Button b)
    {
        if(!b.IsEnabled||!b.IsVisible)throw new Exception("不可用 "+b.Content+" "+Text("StatusLine"));
        var peer=new ButtonAutomationPeer(b);((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
    }
    static async Task Click(string label)
    {
        Press(ButtonIn(w,label));await Task.Delay(160);
    }
    static async Task Wait(Func<bool> ok,string message)
    {
        for(int i=0;i<120;i++){if(ok())return;await Task.Delay(110);}
        throw new Exception(message+" / "+Text("StatusLine"));
    }
    static async Task Confirm(string start,string title)
    {
        await Click(start);
        Window? dialog=null;
        await Wait(()=> (dialog=Application.Current.Windows.Cast<Window>().FirstOrDefault(x=>(x.Title==title||title=="更新预览"&&x.Title.StartsWith("为 "))&&x.IsVisible))!=null,title);
        Press(ButtonIn(dialog!,title));
        await Wait(()=>!dialog!.IsVisible&&Get<Grid>("Pages").IsEnabled,"等待完成 "+start);
        await Task.Delay(120);
    }
    static void Screen(string name)
    {
        w.UpdateLayout();
        var view=(FrameworkElement)w.Content;
        var bmp=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
        bmp.Render(view);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var s=File.Create(Path.Combine(output,name+".png"));encoder.Save(s);
    }
    static void Check(bool ok,string message)
    {
        if(!ok)throw new Exception(message+" "+Text("StatusLine"));
        Console.WriteLine("PASS "+message);
    }
    [STAThread] public static int Main(string[] args)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var checks=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../.."));
        if(!File.Exists(Path.Combine(checks,"F01.csv")))throw new Exception("需要项目测试目录");
        output=Directory.CreateDirectory(Path.Combine(checks,"证据","界面-"+DateTime.Now.ToString("HHmmss"))).FullName;
        string root=Path.Combine(checks,"隔离","UI-"+Guid.NewGuid().ToString("N")[..8]);
        string Make(string dir)=>Directory.CreateDirectory(Path.Combine(root,dir)).FullName;
        var source=Make("虚构收件箱");var first=Make("参考资料");var second=Make("项目材料");
        var rules=Settings.Defaults(Path.Combine(root,"归档"));
        using var profile=new Profile(Make("独立记录"));
        profile.Store(new(source,rules,[first,second]));
        foreach(string name in new[]{"01-实验笔记.txt","02-排期表.txt","01月账单.txt","03-作品集.txt","未命名.txt","01-下载.part"})
            File.WriteAllText(Path.Combine(source,name),name);
        Directory.CreateDirectory(rules[1].Folder);
        File.WriteAllText(Path.Combine(rules[1].Folder,"02-排期表.txt"),"已有内容");
        File.WriteAllText(Path.Combine(first,"湖畔.txt"),"相同文本");
        File.WriteAllText(Path.Combine(second,"山间.txt"),"相同文本");
        Console.WriteLine("WPF UI | "+DateTime.Now.ToString("O")+" | "+root+" | "+output);
        w=new Shell(profile);
        int result=1;
        w.ContentRendered+=async (_,_)=>{
            try
            {
                await Task.Delay(500);
                Screen("01-首页");await Click("整理预览");
                await Click("开始预览");await Wait(()=>Get<Button>("OneButton").IsEnabled,"预览");
                var grid=Get<DataGrid>("PreviewGrid");
                Check(grid.Items.Count==6&&Text("Counts").Contains("需确认 1"),"预览显示冲突和六条来源记录");
                Screen("02-预览");
                var state=Get<ComboBox>("FilterBox");
                state.SelectedIndex=2;
                await Task.Delay(150);
                Check(grid.Items.Count==1&&!Get<Button>("OneButton").IsEnabled&&!Get<Button>("AutoButton").IsEnabled,"H01 只展示冲突时，不可整理隐藏的两项");
                Screen("H01-仅冲突");
                state.SelectedIndex=0;
                var query=Get<TextBox>("QuickFind");
                query.Text=" 作品 ";
                Check(grid.Items.Count==1&&Get<Button>("OneButton").Content.ToString()=="整理筛选结果（1）","H02 只显示文件名命中的一项");
                query.Clear();
                grid.SelectedItem=grid.Items.Cast<Plan>().Single(p=>p.Status=="Keep"&&p.Name=="未命名.txt");
                Check(!Get<Button>("OneButton").IsEnabled,"H03 选中未编号项不可回退整理全部");
                grid.UnselectAll();
                await Confirm("整理全部（2）","确认本次整理");
                var log=Get<DataGrid>("LogGrid");
                Check(log.Items.Count==2&&File.Exists(Path.Combine(rules[0].Folder,"01-实验笔记.txt")),"确认归档并切换到历史");
                Screen("03-记录");
                await Confirm("撤销这批","确认撤销这批");
                Check(Directory.GetFiles(source).Length==6&&log.Items.Count==4,"整批撤销");
                await Click("编号规则");await Click("清空规则");
                Get<TextBox>("Code").Text="77";Get<TextBox>("Category").Text="我的课题";
                string custom=Path.Combine(root,"研究","笔记");
                Get<TextBox>("Destination").Text=custom;
                await Click("加入列表");Screen("04-自定义");
                await Confirm("确认规则并返回","保存规则");
                Check(profile.Load()!.Rules.Single().Code=="77","完全清空并保存自定义规则");
                await Click("开始预览");await Wait(()=>Get<Button>("AutoButton").IsEnabled,"托管按钮");
                await Confirm("整理并开启托管","整理并开启托管");
                var file=Path.Combine(source,"77-新文档.txt");File.WriteAllText(file,"第一版");
                var target=Path.Combine(custom,Path.GetFileName(file));
                await Wait(()=>File.Exists(target)&&log.Items.Count==5,"等待实际托管");
                Check(!File.Exists(file)&&Text("WatchState").Contains("运行"),"定时轮询实际托管一次");
                File.WriteAllText(target,"第二版");await Confirm("撤销选中项","确认撤销");
                await Task.Delay(3400);
                Check(File.ReadAllText(file)=="第二版"&&!File.Exists(target),"托管中撤销保留编辑，跨两轮未重移");
                await Click("暂停托管");
                string untouched=Path.Combine(source,"77-暂停.txt");File.WriteAllText(untouched,"暂停");
                await Task.Delay(3400);Check(File.Exists(untouched),"暂停后两轮未移动");
                await Click("文件分区");await Click("搜索 / 刷新");
                var files=Get<DataGrid>("FileGrid");await Wait(()=>files.Items.Count>=10,"映射检索");
                Get<TextBox>("NameFilter").Text="湖畔";await Click("搜索 / 刷新");await Wait(()=>files.Items.Count==1,"名称查找");
                files.SelectedIndex=0;
                await Click("打开所在位置");
                await Task.Delay(1100);
                Console.WriteLine("Explorer target "+first);
                Get<TextBox>("NameFilter").Text="";await Click("按内容查重");await Wait(()=>files.Items.Count==2,"查重");
                Screen("05-查重");Check(Text("ResultHint").Contains("1 组重复"),"筛选和查重");
                Get<ComboBox>("Scope").SelectedItem=first;await Click("移除映射");
                Check(profile.Load()!.Maps.Length==1&&File.Exists(Path.Combine(first,"湖畔.txt")),"解除映射保留原件");
                await Click("整理预览");await Click("开始预览");await Wait(()=>Get<Button>("OneButton").IsEnabled,"再次预览");
                var kept=grid.Items.Cast<Plan>().First(p=>p.Name=="未命名.txt");grid.SelectedItem=kept;
                await Confirm("批量指定分类…","更新预览");
                Check(grid.Items.Cast<Plan>().Any(p=>p.Manual=="77"&&p.Status=="Ready"),"手动分类更新预览");
                // Two legacy reports and an unrelated ready file. Filter then batch-assign.
                foreach(var n in new[]{"周报 A.txt","周报 B.txt","77-先保留.txt"})File.WriteAllText(Path.Combine(source,n),n);
                await Click("开始预览");await Wait(()=>Get<Button>("OneButton").IsEnabled,"可归档");
                query.Text="周报";await Click("全选可见");
                Check(grid.SelectedItems.Count==2,"H04 一次选中同名关键词的两份旧文件");
                await Confirm("批量指定分类…","更新预览");
                Check(grid.SelectedItems.Count==2&&Get<Button>("OneButton").Content.ToString()=="整理选中（2）"&&File.Exists(Path.Combine(source,"周报 A.txt")),"H05 批量指派只更新预览并选中两份");
                Screen("H05-选择");
                await Confirm("整理选中（2）","确认本次整理");
                Check(new[]{"周报 A.txt","周报 B.txt"}.All(n=>File.ReadAllText(Path.Combine(custom,n))==n)&&File.Exists(Path.Combine(source,"77-先保留.txt")),"H06 只归档选中两份，另一个可归档项留在原处");
                await Confirm("撤销这批","确认撤销这批");
                Check(new[]{"周报 A.txt","周报 B.txt"}.All(n=>File.ReadAllText(Path.Combine(source,n))==n),"H07 恢复两份原名和内容");
                await Click("整理预览");
                File.WriteAllText(Path.Combine(source,"77-另一个.txt"),"保留");
                await Click("开始预览");await Wait(()=>Get<Button>("OneButton").IsEnabled,"检查过滤归档");
                query.Text="先保留";await Task.Delay(130);
                await Confirm("整理筛选结果（1）","确认本次整理");
                Check(File.Exists(Path.Combine(custom,"77-先保留.txt"))&&File.Exists(Path.Combine(source,"77-另一个.txt")),"H08 只执行单项筛选结果，隐藏项不动");
                await Click("整理预览");await Click("开始预览");
                await Wait(()=>Get<Button>("AutoButton").IsEnabled,"最后一次托管");
                await Confirm("整理并开启托管","整理并开启托管");
                await Click("收起到托盘");
                Check(!w.IsVisible,"H09 主窗口隐藏");
                var fresh=Path.Combine(source,"77-后台测试.txt");
                File.WriteAllText(fresh,"模拟保存");
                await Wait(()=>File.Exists(Path.Combine(custom,"77-后台测试.txt"))&&!File.Exists(fresh),"后台新文件归档");
                Check(!w.IsVisible&&File.ReadAllText(Path.Combine(custom,"77-后台测试.txt"))=="模拟保存","H10 不打开主窗口即可持续归档");
                w.Show();await Task.Delay(220);
                await Click("暂停托管");
                await Click("我的文件");
                var workspace=Make("整理练习");
                foreach(var n in new[]{"期末复习.pdf","实验记录.txt","课表.xlsx","desktop.ini","演示汇报.pptx","相册.jpg","论文初稿.docx"}) File.WriteAllText(Path.Combine(workspace,n),n);
                File.SetAttributes(Path.Combine(workspace,"desktop.ini"),FileAttributes.System);


                var desk=Get<DataGrid>("DeskList");
                var shellMethod=typeof(Shell).GetMethod("OpenDesk",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                await (Task)shellMethod.Invoke(w,[workspace,true])!;
                await Task.Delay(180);
                DeskItem Row(string name)=>desk.Items.Cast<DeskItem>().Single(i=>i.Name==name);
                desk.SelectedItem=Row("desktop.ini");
                Check(!Get<Button>("EditName").IsEnabled&&!Get<Button>("MoveFiles").IsEnabled&&Text("StatusLine").Contains("系统"),"J08 系统项保护与原因");
                async Task Input(string label,string value,string accept)
                {
                    await Click(label);
                    Window? d=null;
                    await Wait(()=>(d=Application.Current.Windows.Cast<Window>().FirstOrDefault(x=>x!=w&&x.IsVisible))!=null,label);
                    Tree(d!).OfType<TextBox>().Single().Text=value;
                    Press(ButtonIn(d!,accept));
                    await Wait(()=>!d!.IsVisible&&Get<Grid>("Pages").IsEnabled,label);
                }
                await Input("＋  新建文件夹","学习笔记","创建文件夹");
                Check(Directory.Exists(Path.Combine(workspace,"学习笔记")),"J09 创建文件夹");
                desk.SelectedItem=Row("实验记录.txt");
                await Input("重命名","光学实验.txt","保存新名称");
                Check(File.ReadAllText(Path.Combine(workspace,"光学实验.txt"))=="实验记录.txt","J10 改名保留内容");
                desk.SelectedItem=Row("光学实验.txt");
                await Input("移动到…",Path.Combine(workspace,"学习笔记"),"移动 1 项");
                Check(File.Exists(Path.Combine(workspace,"学习笔记","光学实验.txt")),"J11 移动到现有子目录");
                desk.SelectedItems.Add(Row("期末复习.pdf"));desk.SelectedItems.Add(Row("课表.xlsx"));await Task.Delay(160);Screen("J12-多选");
                await Input("新建分组","课程资料","创建并移入 2 项");
                Check(Directory.GetFiles(Path.Combine(workspace,"课程资料")).Length==2,"J12 多选创建分组");
                await Click("归档记录");await Confirm("撤销这批","确认撤销这批");
                Check(Directory.GetFiles(Path.Combine(workspace,"课程资料")).Length==0&&File.Exists(Path.Combine(workspace,"课表.xlsx")),"J13 分组撤销且保留空目录");
                await Click("我的文件");await Wait(()=>desk.Items.Count==8&&Get<Grid>("Pages").IsEnabled,"文件刷新");
                desk.SelectedItem=Row("desktop.ini");await Task.Delay(160);Screen("J14-保护");
                Get<TextBox>("DeskQuery").Text="期末";Check(desk.Items.Count==1,"J14 当前目录过滤");
                Get<TextBox>("DeskQuery").Text="";
                await Click("收藏");Check(profile.Load()!.Maps.Contains(workspace),"J15 收藏同步映射");
                await Click("文件分区");Get<TextBox>("NameFilter").Text="演示汇报";await Click("搜索 / 刷新");
                await Wait(()=>files.Items.Count==1&&Get<Grid>("Pages").IsEnabled,"收藏检索");
                files.SelectedIndex=0;await Click("在我的文件中整理");
                await Wait(()=>desk.SelectedItem is DeskItem {Name:"演示汇报.pptx"},"定位可编辑项目");
                Check(Get<Button>("EditName").IsEnabled,"J16 搜索定位后可直接改名");
                await Click("我的文件");
                await (Task)shellMethod.Invoke(w,[workspace,true])!;
                desk.SelectedItem=Row("课程资料");
                await Input("重命名","专题.01","保存新名称");
                Check(Directory.Exists(Path.Combine(workspace,"专题.01")),"K12 文件夹可重命名");
                var other=Environment.GetEnvironmentVariable("GUIYU_CROSS_TEST");
                string aim=string.IsNullOrWhiteSpace(other)?first:Directory.CreateDirectory(Path.Combine(other,Guid.NewGuid().ToString("N"))).FullName;
                desk.SelectedItem=Row("学习笔记");
                await Input("移动到…",aim,"移动 1 项");
                Check(File.ReadAllText(Path.Combine(aim,"学习笔记","光学实验.txt"))=="实验记录.txt"&&!Directory.Exists(Path.Combine(workspace,"学习笔记")),"K13 文件夹真实窗口移动 "+Path.GetPathRoot(aim));
                await Click("归档记录");await Confirm("撤销选中项","确认撤销");
                Check(File.Exists(Path.Combine(workspace,"学习笔记","光学实验.txt"))&&!Directory.Exists(Path.Combine(aim,"学习笔记")),"K14 整目录撤销");
                result=0;
            }
            catch(Exception ex){Console.WriteLine("FAIL "+ex);Screen("失败");}
            finally{app.Shutdown(result);}
        };
        app.Run(w);
        return result;
    }
}



