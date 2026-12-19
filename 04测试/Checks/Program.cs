using Harbor;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

string checks=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../.."));
if(!File.Exists(Path.Combine(checks,"F01.csv")))throw new Exception("请在项目 04测试 中构建运行");
string root=Directory.CreateDirectory(Path.Combine(checks,"隔离",Guid.NewGuid().ToString("N"))).FullName;
Console.WriteLine($"归屿 V0.1 | {DateTime.Now:O} | {RuntimeInformation.OSDescription} | .NET {Environment.Version} | {root}");
int failures=0;
void Expect(bool value,string why="断言不成立"){if(!value)throw new Exception(why);}
void Run(string key,string title,Action<Fixture> action)
{
    using var f=new Fixture(Path.Combine(root,key));
    try{action(f);Console.WriteLine($"PASS {key} | {title}");}
    catch(Exception e){Console.WriteLine($"FAIL {key} | {e}"); failures++;}
}
string Snapshot(string p)=>string.Join("\n",Directory.GetFileSystemEntries(p,"*",SearchOption.AllDirectories).Order()
    .Select(x=>Path.GetRelativePath(p,x)+(File.Exists(x)?":"+Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(x))):"/")));
Run("F01","固定清单 22 项，逐行检查状态、原名和目录",f=>{
    int i=0;
    foreach(string line in File.ReadLines(Path.Combine(checks,"F01.csv")))
    {
        var c=line.Split(','); i++;
        var rules=c[1] switch{
            "custom"=>new[]{new Rule("77","手作",f.PathFor("自选","深层","叶"))},
            "disabled"=>new[]{f.S.Rules[0] with {Enabled=false}},
            _=>f.S.Rules};
        var s=f.S with {Rules=rules};
        if(c[1]=="exists")f.Put(c[0],"existing",rules.First(r=>r.Code==c[3]).Folder);
        var plan=f.E.Preview(s,f.Put(c[0]));
        Console.WriteLine($"   {i:00} {c[0]} / {c[1]} | {c[2]} → {plan.Status} | {plan.Reason} | {(plan.Target==null?"-":Path.GetRelativePath(f.Root,plan.Target))}");
        Expect(plan.Status==c[2],line);
        if(c[3]!="-")Expect(plan.Target==Path.Combine(rules.First(r=>r.Code==c[3]).Folder,c[0]),line);
    }
    Expect(i==22);
});
Run("T01","只读预览后释放实例，文件清单及 SHA-256 未变，目标未建，子目录不归档",f=>{
    f.Put("01-记录.txt");f.Put("02-深层.txt","deep",Path.Combine(f.S.Source,"深层"));
    var before=Snapshot(f.S.Source); var rows=f.Scan();f.Restart();
    Expect(rows.Count==1&&rows[0].Status=="Ready"&&Snapshot(f.S.Source)==before&&!Directory.Exists(f.Dest)&&f.E.History().Count==0);
});
Run("T02","默认归档，改 01，重启读取，清空重建 77，旧文件不迁移，手动归档",f=>{
    f.Put("01-旧.txt"); var old=f.Move().Single();Expect(old.State=="Done",old.Message);
    f.Save(f.S with {Rules=[new("01","项目",f.PathFor("项目"))]});f.Restart();
    f.Put("01-报告.docx");Expect(f.Move().Single().Target==f.PathFor("项目","01-报告.docx")&&File.Exists(old.Target));
    f.Save(f.S with {Rules=[]});f.Restart();Expect(f.S.Rules.Length==0);
    f.Save(f.S with {Rules=[new("77","新分类",f.PathFor("我的","计划"))]});f.Restart();
    f.Put("77-导图.md");Expect(f.Move().Single().State=="Done");var un=f.Put("随笔.md");
    Expect(f.E.Execute(f.S,[f.E.Preview(f.S,un,"77")]).Single().State=="Done"&&File.Exists(old.Target));
});
Run("T03","无号、未知、月份、多级、有效连字符和停用",f=>{
    foreach(var n in new[]{"随笔.txt","99-记录.txt","01月账单.xlsx","01-02-记录.txt"}) f.Put(n);
    Expect(f.Scan().All(x=>x.Status=="Keep"&&x.Reason.Length>0));Expect(Naming.Parse("07-A-B").Code=="07");
    f.Save(f.S with {Rules=[f.S.Rules[0] with {Enabled=false}]});f.Put("01-没启用.txt");Expect(f.Move().Count==0);
});
Run("T04","目标原有同名，预览后新增同名，均保留两端",f=>{
    var a=f.Put("01-报告.txt","a");var p=f.Scan();var b=f.Put("01-报告.txt","b",f.S.Rules[0].Folder);
    var r=f.Scan().Single();Expect(r.Status=="Conflict"&&r.Reason.Contains(b));
    Expect(f.E.Execute(f.S,p).Single().State=="Failed"&&File.ReadAllText(a)=="a"&&File.ReadAllText(b)=="b");
});
Run("T05","并发双击、重复快照、托管仅一次成功，稳定两轮",f=>{
    f.Put("01-一.txt");var p=f.Scan();
    Parallel.Invoke(()=>f.E.Execute(f.S,p),()=>f.E.Execute(f.S,p));
    var stable=new Stability();var skip=new HashSet<string>();Expect(stable.Tick(p.Concat(p),skip).Count==0);
    Expect(stable.Tick(p,skip).Count==1&&stable.Tick(p,skip).Count==0);
    f.E.Execute(f.S,p,true);Expect(f.E.History().Count(x=>x.State=="Done")==1);
});
Run("T06","三项预览后锁住一项，另两项成功，解锁单独重试，批次撤销",f=>{
    f.Put("01-A.txt");var b=f.Put("02-B.txt");f.Put("03-C.txt");
    var p=f.Scan();List<Entry> r;
    using(var l=File.Open(b,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){r=f.E.Execute(f.S,p);
        Expect(r.Count==3&&r.Count(x=>x.State=="Done")==2&&r.Single(x=>x.Source==b).State=="Failed"&&File.Exists(b),string.Join("|",r.Select(x=>x.Message)));}
    var retry=f.Move().Single(); Expect(retry.Source==b&&retry.State=="Done");
    var u=f.E.Undo(r.First(x=>x.State=="Done").Id,true);Expect(u.Count==2&&u.All(x=>x.State=="Done")&&File.Exists(retry.Target));
});
Run("T07","原位编辑保留新内容，撤销例外重启有效，主动再归档，原处冲突不覆盖",f=>{
    f.Put("01-报告.txt");var e=f.Move().Single();File.WriteAllText(e.Target,"new");
    Expect(f.E.Undo(e.Id).Single().State=="Done"&&File.ReadAllText(e.Source)=="new");f.Restart();
    Expect(f.Scan().Single().Status=="Keep"&&f.E.Execute(f.S,[f.E.Preview(f.S,e.Source)],true).Single().State=="Failed");
    var e2=f.E.Execute(f.S,[f.E.Preview(f.S,e.Source,"01")]).Single();Expect(e2.State=="Done");
    File.WriteAllText(e.Source,"another");var result=f.E.Undo(e2.Id).Single();
    Expect(result.State=="Failed"&&File.ReadAllText(e.Source)=="another"&&File.ReadAllText(e.Target)=="new");
});
Run("T08","已移动未记完，重启只核对；两端存在要求人工检查；只有来源判未移动",f=>{
    f.Put("01-A");f.Put("01-B");f.Put("01-C");
    var p=f.Scan();var r=f.Move();
    foreach(var e in r)f.P.Log.Save(e with {State="Pending"});
    File.WriteAllText(r[1].Source,"other");File.Move(r[2].Target,r[2].Source);
    f.Restart();var a=f.E.Recover();Expect(a.Count==3&&a.Count(x=>x.State=="Done")==1&&a.Count(x=>x.State=="Review")==1&&a.Count(x=>x.State=="Failed")==1);
    Expect(f.E.Recover().Count==1&&f.E.History().Count==3&&File.Exists(r[1].Source)&&File.Exists(r[1].Target));
});
Run("T09","暂停、循环、越界、伪造目标、重号和规则过期",f=>{
    var monitor=new MonitorLoop(f.E);monitor.Pause();string file=f.Put("01-暂停.txt");
    Expect(monitor.Poll(f.S).Count==0&&File.Exists(file));
    foreach(string bad in new[]{f.S.Source,Path.Combine(f.S.Source,"子"),f.Root,f.PathFor("资料","..","外部")})
    {try{Guard.Check(f.S with {Rules=[new("01","X",bad)]});throw new Exception("未拦截 "+bad);}catch(IOException){}}
    try{Guard.Check(f.S with {Rules=[f.S.Rules[0],f.S.Rules[0]]});throw new Exception("重复编号");}catch(IOException){}
    var p=f.Scan().Single();Expect(f.E.Execute(f.S,[p with {Target=f.PathFor("伪造")}]).Single().State=="Failed");
    f.Save(f.S with {Rules=[]});Expect(f.E.Execute(f.S,[p]).Single().State=="Failed"&&File.Exists(file));
});
Run("T10","双目录映射，外部刷新，名称/路径/类型，解除无损，缺失位置可见",f=>{
    var a=f.PathFor("甲");var b=f.PathFor("乙");var x=f.Put("报告.txt","x",a);
    Directory.CreateDirectory(b);f.Save(f.S with {Maps=[a,b]});f.Restart();
    Listing Search()=>Catalog.Scan(f.S.Places(),default);
    Expect(Search().Files.Count==1);var y=f.Put("报告.txt","y",b);
    Expect(Catalog.Filter(Search().Files,"报告","txt","").Count()==2&&Catalog.Filter(Search().Files,"","",".\\乙".TrimStart('.')).Single().FullPath==y);
    f.Save(f.S with {Maps=[b]});Expect(Search().Files.Count==1&&File.Exists(x)&&Search().Errors.Count>0);
});
Run("T11","先大小再内容，只有异名同内容归一组，未删文件",f=>{
    f.Put("一.txt","abc"); f.Put("二.txt","abc");f.Put("同名","xyz");f.Put("同名","xya",Path.Combine(f.S.Source,"子"));
    var before=Snapshot(f.S.Source);var d=Catalog.FindCopies(Catalog.Scan([f.S.Source],default),default);
    Expect(d.Count==2&&d.All(x=>x.File.FullPath.EndsWith(".txt"))&&d[0].Group==d[1].Group&&Snapshot(f.S.Source)==before);
});
Run("T12","跨卷路径判定、占位属性模拟、真实下载后缀与占用写入；未接触其他卷或云盘",f=>{
    Expect(Guard.Pair(@"D:\虚构",@"C:\虚构")?.Contains("跨卷")==true);
    foreach(int a in new[]{0x1000,0x40000,0x400000,0x400})Expect(Guard.AttributesIssue((FileAttributes)a)!=null);
    f.Put("01-下载.crdownload");var p=f.Put("01-写入.bin");using var w=File.Open(p,FileMode.Open,FileAccess.Write,FileShare.Read);
    Expect(f.Scan().All(x=>x.Status=="Skip"&&x.Reason.Length>0)&&File.Exists(p));
});
Run("R01","替换文件、改写预览及撤销目标身份变化时拒绝操作",f=>{
    var path=f.Put("01-A.txt","123");var p=f.Scan();File.AppendAllText(path,"4");
    Expect(f.E.Execute(f.S,p).Single().State=="Failed");
    var m=f.Move().Single();File.Move(m.Target,m.Target+".bak");File.WriteAllText(m.Target,"other");
    Expect(f.E.Undo(m.Id).Single().State=="Failed"&&File.Exists(m.Target)&&!File.Exists(path));
});
Run("R02","托管启动基线、稳定、变化、自动移动、暂停和撤销",f=>{
    f.Put("01-既有.txt");var loop=new MonitorLoop(f.E);loop.Start(f.S);
    var p=f.Put("02-后续.txt");Expect(loop.Poll(f.S).Count==0);
    File.AppendAllText(p,"a");Expect(loop.Poll(f.S).Count==0);
    var e=loop.Poll(f.S).Single();Expect(e.State=="Done"&&e.Kind=="Auto"&&File.Exists(e.Target));
    f.E.Undo(e.Id);Expect(loop.Poll(f.S).Count+loop.Poll(f.S).Count==0&&File.Exists(p));
    loop.Pause();f.Put("01-暂停.txt");Expect(loop.Poll(f.S).Count==0&&f.Scan().Count==3);
});
Run("R03","独立回归组，重叠根、空文件与取消",f=>ExtraChecks.Run(f.Root));
Run("R04","损坏日志阻止操作",f=>{
    var file=f.Put("01-文件");var p=f.Scan();f.Put("bad.json","{",Path.Combine(f.P.Home,"history"));
    try{f.E.Execute(f.S,p);throw new Exception("未拦截损坏日志");}catch(InvalidDataException){}
    Expect(File.Exists(file));
});
Run("R05","仅添加映射不授权默认来源，移除映射不抹掉已确认规则",f=>{
    using var separate=new Profile(f.PathFor("新配置"));
    string place=Directory.CreateDirectory(f.PathFor("只读分区")).FullName;
    separate.StoreMappings([place]);Expect(separate.Load()!.Places().SequenceEqual([place]));
    f.P.StoreMappings([place]);f.P.StoreMappings([]);Expect(f.P.Load()!.Revision()==f.S.Revision());
    try{f.P.Store(f.S with {Source=f.P.Home});throw new Exception("未拦截数据目录");}catch(IOException){}
});
Run("R06","实际隐藏文件、临时扩展、同名目录，未意外归档",f=>{
    var path=f.Put("01-隐藏.txt");File.SetAttributes(path,FileAttributes.Hidden);
    f.Put("01-下载.part");f.Put("01-同名.txt");Directory.CreateDirectory(Path.Combine(f.S.Rules[0].Folder,"01-同名.txt"));
    var rows=f.Scan();Expect(rows.Count(x=>x.Status=="Skip")==2&&rows.Count(x=>x.Status=="Conflict")==1&&f.Move().Count==0);
});
Run("R07","无预览篡改，规则已在磁盘变化时拒绝旧快照",f=>{
    var p=f.Put("01-旧.txt");var list=f.Scan();f.P.Store(f.S with {Rules=[]});
    try{f.E.Execute(f.S,list);throw new Exception("旧快照仍生效");}catch(IOException){}
    Expect(File.Exists(p)&&!Directory.Exists(f.Dest));
});
Run("N01","按盘识别已有编号，嵌套目录归档、撤销、持久化",f=>{
    var disk=Directory.CreateDirectory(f.PathFor("盘")).FullName;
    var second=Directory.CreateDirectory(Path.Combine(disk,"01-学习","02课程","04 实验")).FullName;
    Directory.CreateDirectory(Path.Combine(disk,"02-工作","02课程"));
    var prop=StorageSpace.Propose(disk,false);
    Expect(!Directory.Exists(prop.Config.Source)&&prop.Config.Rules.Length==2);
    prop.Accept(f.P);f.Restart();
    var orig=f.Put("01-02-04-实验报告.docx");
    var p=f.Scan().Single();Expect(p.Target==Path.Combine(second,Path.GetFileName(orig)),p.Reason);
    var e=f.Move().Single();Expect(File.Exists(p.Target)&&!File.Exists(orig));
    Expect(f.E.Undo(e.Id,false).Single().State=="Done"&&File.Exists(orig));
    f.Put("01-09-笔记.txt");Expect(f.Scan().All(v=>v.Status=="Keep"));
});
Run("N02","托管自动补建及重复编号保护",f=>{
    var disk=Directory.CreateDirectory(f.PathFor("盘")).FullName;
    var parent=Directory.CreateDirectory(Path.Combine(disk,"01-学习")).FullName;
    Directory.CreateDirectory(Path.Combine(parent,"02课程"));
    Directory.CreateDirectory(Path.Combine(parent,"02归档"));
    var prop=StorageSpace.Propose(disk,true);
    prop.Accept(f.P);f.Restart();
    var monitor=new MonitorLoop(f.E);monitor.Start(f.S);
    var a=f.Put("01-02-报告.txt");var b=f.Put("01-07-笔记.txt");
    var d=f.Put("01-02-2026-01.txt");
    Expect(!Directory.Exists(Path.Combine(parent,"07")));
    for(int i=0;i<4;i++){Thread.Sleep(180);monitor.Poll(f.S);}
    Expect(File.Exists(a)&&File.Exists(d)&&File.Exists(Path.Combine(parent,"07",Path.GetFileName(b)))&&!File.Exists(b));
    monitor.Pause();
    f.Save(f.S with {Rules=[..f.S.Rules,new Rule("01-02","指定",Path.Combine(parent,"02课程"))]});
    Expect(f.Scan().Single(x=>x.Source==a).Target==Path.Combine(parent,"02课程",Path.GetFileName(a)));
});
Run("N03","同号顶层不猜、无默认规则不私自建立",f=>{
    var disk=Directory.CreateDirectory(f.PathFor("盘")).FullName;
    foreach(var name in new[]{"03竞赛","03-课程","04-生活","2026-资料","01月账单"})Directory.CreateDirectory(Path.Combine(disk,name));
    var space=StorageSpace.Propose(disk,false);
    Expect(space.Config.Rules.Single().Code=="04"&&space.Warnings.Length==1);
    Expect(NumberPath.Read("01-02-03-04-05-06-07-笔记.txt")==null);
});
Run("N04","手动父级优先于同号目录，不能回退到别的位置",f=>{
    var root=Directory.CreateDirectory(f.PathFor("盘")).FullName;
    var a=Directory.CreateDirectory(Path.Combine(root,"01-学习","02资料","04实验")).FullName;
    var b=Directory.CreateDirectory(Path.Combine(root,"01-学习","02课程","04实验")).FullName;
    var space=StorageSpace.Propose(root,true);
    space.Accept(f.P); f.Restart();
    var file=f.Put("01-02-04-报告.txt");
    Expect(f.Scan().Single().Status=="Keep");
    var manual=new Rule("01-02","课程",Path.GetDirectoryName(b)!);
    f.Save(f.S with{Rules=[..f.S.Rules,manual]});
    Expect(f.Scan().Single().Target==Path.Combine(b,Path.GetFileName(file)));
    var planned=f.Scan();
    Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(b)!,"04备选"));
    Expect(f.E.Execute(f.S,planned).Single().State=="Failed"&&File.Exists(file));
});
Run("J03","名称校验独立测试",f=>{NameCases.Run();Expect(NameCheck.Error("CON .txt")!=null&&NameCheck.Error("COM¹.doc")!=null);});
Run("J04","先改名再移动，重启后按反序撤销",f=>{
    var a=f.Put("原名.md","1");var s=f.S.Source;
    var first=f.E.Organize(s,f.E.Browse(s),s,"新名.md").Single();Expect(first.State=="Done",first.Message);
    var t=f.E.CreateGroup(s,"自选分组");
    var move=f.E.Organize(s,f.E.Browse(s).Where(i=>i.Editable&&!i.IsFolder),t).Single();Expect(move.State=="Done",move.Message);
    Expect(f.E.Undo(first.Id).Single().State=="Failed");
    File.AppendAllText(move.Target,"2");f.Restart();
    Expect(f.E.Undo(move.Id).Single().State=="Done");
    Expect(f.E.Undo(first.Id).Single().State=="Done"&&File.ReadAllText(a)=="12");
});
Run("J05","保护系统属性、隐藏、只读、系统名和程序文件，禁止编号绕开",f=>{
    foreach(var attr in new[]{FileAttributes.System,FileAttributes.Hidden,FileAttributes.ReadOnly})
        File.SetAttributes(f.Put("01-"+attr+".txt"),attr);
    f.Put("desktop.ini");f.Put("01-驱动.sys");f.Put("01-示例.dll");
    var items=f.E.Browse(f.S.Source);
    Expect(items.Count==6&&items.All(x=>!x.Editable&&x.Block!=null));
    Expect(f.Scan().All(x=>x.Status=="Skip"));
    var path=f.Put("旧资料.txt");var item=f.E.Browse(f.S.Source).Single(x=>x.Editable);
    File.SetAttributes(path,FileAttributes.System);
    Expect(f.E.Organize(f.S.Source,[item],f.S.Source,"新资料.txt").Single().State=="Failed"&&File.Exists(path));
});
Run("J06","批量加入分组、同名冲突、空组保留、越界拒绝",f=>{
    var s=f.S.Source;f.Put("A.txt","A");f.Put("B.txt","B");var items=f.E.Browse(s);
    var t=f.E.CreateGroup(s,"合集");f.Put("A.txt","other",t);
    var results=f.E.Organize(s,items,t);
    Expect(results.Count(x=>x.State=="Done")==1&&File.ReadAllText(Path.Combine(t,"A.txt"))=="other");
    Expect(f.E.Undo(results.Single(x=>x.State=="Done").Id,true).Any(x=>x.State=="Done")&&File.Exists(Path.Combine(s,"B.txt")));
    foreach(var name in new[]{"..\\外部","A:ads","CON","a.txt "})
    {try{f.E.CreateGroup(s,name);throw new Exception("未拦截");}catch(IOException){}}
    Expect(f.E.Organize(s,[items.Single(x=>x.Name=="A.txt")],s,"B.txt").Single().State=="Failed");
});
Run("J07","跨目录手动移动版本检查、扩展名锁定、仅映射不改规则",f=>{
    var s=f.S.Source;var t=Directory.CreateDirectory(f.PathFor("外部分组")).FullName;
    var a=f.Put("资料.txt");var p=f.E.Browse(s);File.AppendAllText(a,"new");
    Expect(f.E.Organize(s,p,t).Single().State=="Failed"&&File.Exists(a));
    try{f.E.Organize(s,f.E.Browse(s),s,"资料.exe");throw new Exception("未拦截");}catch(IOException){}
    Expect(f.E.Organize(s,f.E.Browse(s),t).Single().State=="Done"&&f.P.Load()!.Source==s);
});Run("K02","整目录重命名、移动、反向撤销及冲突",f=>TransferChecks.Run(f.PathFor("目录测试")));
if(Environment.GetEnvironmentVariable("GUIYU_CROSS_TEST") is {Length:>5} temp)
{
    var second=Path.Combine(temp,Guid.NewGuid().ToString("N"));
    if(!Path.IsPathFullyQualified(second)||Guard.Same(second[..3],root[..3])||Directory.Exists(second))throw new IOException("需要另一卷的独立目录");
    Directory.CreateDirectory(second);
    Console.WriteLine($"第二卷独立测试目录 {second}");
    Run("K04","跨盘文件改名、转移、编辑、重启、反向撤销",f=>{
        var s=f.S.Source;var a=f.Put("样本.txt","初始文本");var edit=f.E.Organize(s,f.E.Browse(s),s,"测试.txt").Single();
        var move=f.E.Organize(s,f.E.Browse(s),second).Single();
        Expect(move.State=="Done"&&move.VerifiedCopy&&File.ReadAllText(move.Target)=="初始文本"&&!File.Exists(move.Source),move.Message);
        File.AppendAllText(move.Target,"编辑");f.Restart();
        var undo=f.E.Undo(move.Id).Single();Expect(undo.State=="Done"&&File.ReadAllText(undo.Target)=="初始文本编辑",undo.Message);
        Expect(f.E.Undo(edit.Id).Single().State=="Done"&&File.Exists(a));
    });
    Run("K05","跨盘嵌套目录、空文件与空目录、内容比对和撤销",f=>{
        string folder=Path.Combine(f.S.Source,"课程.资料");
        Directory.CreateDirectory(Path.Combine(folder,"空目录"));
        var sub=Directory.CreateDirectory(Path.Combine(folder,"子","深层")).FullName;
        File.WriteAllBytes(Path.Combine(sub,"大文件.bin"),new byte[3000001]);File.WriteAllText(Path.Combine(sub,"空.txt"),"");
        File.WriteAllText(Path.Combine(folder,"说明.txt"),"稿件");string original=Snapshot(folder);
        var action=f.E.Organize(f.S.Source,f.E.Browse(f.S.Source),second).Single();
        Expect(action.State=="Done"&&!Directory.Exists(folder)&&Snapshot(action.Target)==original,action.Message);
        f.Restart();var undo=f.E.Undo(action.Id).Single();Expect(undo.State=="Done"&&Snapshot(folder)==original,undo.Message);
    });
    Run("K06","跨盘冲突、子项受保护、额外数据流和取消均保留源",f=>{
        var s=f.S.Source;var original=f.Put("重名.txt","原件");var conflict=f.Put("重名.txt","保留",second);
        Expect(f.E.Organize(s,f.E.Browse(s),second).Single().State=="Failed"&&File.ReadAllText(original)=="原件"&&File.ReadAllText(conflict)=="保留");
        var dir=Directory.CreateDirectory(Path.Combine(s,"受保护")).FullName;
        f.Put("测试.sys","sample",dir);
        Expect(f.E.Organize(s,f.E.Browse(s).Where(x=>x.IsFolder),second).Single().State=="Failed"&&Directory.Exists(dir));
        var hidden=f.Put("有数据流.txt");File.WriteAllText(hidden+":extra","保留数据");
        var ads=f.E.Organize(s,f.E.Browse(s).Where(x=>x.FullPath==hidden),second).Single();
        Expect(ads.State=="Failed"&&ads.Message.Contains("附加数据流")&&File.ReadAllText(hidden+":extra")=="保留数据",ads.Message);
        var cancel=f.Put("取消.txt");var result=f.E.Organize(s,f.E.Browse(s).Where(x=>x.FullPath==cancel),second,token:new CancellationToken(true));
        Expect(result.Count==0&&File.Exists(cancel));
    });
    Run("K07","跨盘归档与托管，撤销后跨轮跳过",f=>{
        f.Save(f.S with{Rules=[new("01","手作",Path.Combine(second,"归档"))]});
        var loop=new MonitorLoop(f.E);loop.Start(f.S);var src=f.Put("01-托管.txt");
        loop.Poll(f.S);var e=loop.Poll(f.S).Single();Expect(e.State=="Done"&&e.VerifiedCopy,e.Message);
        var back=f.E.Undo(e.Id).Single();Expect(back.State=="Done",back.Message);
        Expect(File.Exists(src)&&loop.Poll(f.S).Count+loop.Poll(f.S).Count==0);
    });
    Run("K08","中途取消，保留来源，重启只核对不自动移除",f=>{
        var path=f.Put("取消复制.txt","不可丢");
        using var cancel=new CancellationTokenSource();
        var step=new WatchStep(msg=>{if(msg.Contains("跨盘复制"))cancel.Cancel();});
        var e=f.E.Organize(f.S.Source,f.E.Browse(f.S.Source),second,token:cancel.Token,progress:step).Single();
        Expect(e.State=="Review"&&File.ReadAllText(path)=="不可丢"&&!File.Exists(e.Target),e.Message);
        f.Restart();Expect(f.E.Recover().Single().State=="Review"&&File.Exists(path));
    });
    Run("K09","临时副本写完时出现同名目标，不能覆盖",f=>{
        string path=f.Put("竞态.txt","源");var dest=Path.Combine(second,"竞态.txt");
        var step=new WatchStep(msg=>{if(msg.Contains("跨盘复制"))File.WriteAllText(dest,"先到");});
        var e=f.E.Organize(f.S.Source,f.E.Browse(f.S.Source),second,progress:step).Single();
        Expect(e.State=="Review"&&File.ReadAllText(path)=="源"&&File.ReadAllText(dest)=="先到",e.Message);
    });
    Run("K10","最终副本受外部改变时保留源文件",f=>{
        var path=f.Put("校验失败.bin","完整内容");
        var dest=Path.Combine(second,"校验失败.bin");
        var step=new WatchStep(msg=>{if(msg.Contains("核对最终位置"))File.WriteAllText(dest,"改变内容");});
        var e=f.E.Organize(f.S.Source,f.E.Browse(f.S.Source),second,progress:step).Single();
        Expect(e.State=="Review"&&File.ReadAllText(path)=="完整内容"&&File.ReadAllText(dest)=="改变内容",e.Message);
    });
    Run("K11","目录新增成员后撤销拦截，不碰后续资料",f=>{
        string path=Directory.CreateDirectory(Path.Combine(f.S.Source,"归档后新增")).FullName;
        var e=f.E.Organize(f.S.Source,f.E.Browse(f.S.Source),second).Single();Expect(e.State=="Done",e.Message);
        var fresh=f.Put("后来.txt","新增",e.Target);var undo=f.E.Undo(e.Id).Single();
        Expect(undo.State=="Failed"&&File.ReadAllText(fresh)=="新增"&&!Directory.Exists(path));
    });
}
Console.WriteLine($"失败数 {failures}");return failures==0?0:1;

sealed class Fixture:IDisposable
{
    public string Root,Dest;
    public Settings S;
    public Profile P;
    public Engine E;
    public Fixture(string root)
    {
        Root=root; Dest=PathFor("整理");
        S=new(Directory.CreateDirectory(PathFor("来源")).FullName,Settings.Defaults(Dest),[]);
        P=new Profile(PathFor("data"));P.Store(S);E=new(P);
    }
    public string PathFor(params string[] parts)=>Path.Combine([Root,..parts]);
    public void Restart(){P.Dispose();P=new Profile(PathFor("data"));E=new(P);S=P.Load()!;}
    public void Save(Settings s){P.Store(s);S=s;}
    public string Put(string name,string text="实验",string? dir=null)
    {
        string p=Path.Combine(Directory.CreateDirectory(dir??S.Source).FullName,name);
        File.WriteAllText(p,text);return p;
    }
    public List<Plan> Scan()=>E.Scan(S);
    public List<Entry> Move()=>E.Execute(S,Scan());
    public void Dispose()=>P.Dispose();
}



sealed class WatchStep(Action<string> step):IProgress<string>{public void Report(string text)=>step(text);}

