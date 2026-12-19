using Microsoft.Win32.SafeHandles;

namespace Harbor;

public sealed partial class Engine(Profile profile)
{
    readonly object gate = new();
    public List<Entry> History() => profile.Log.Read();
    public static HashSet<string> Exceptions(IEnumerable<Entry> entries) => entries
        .Where(x=>x.State=="Done").OrderByDescending(x=>x.Time).GroupBy(x=>x.Identity)
        .Where(g=>g.First().Kind=="Undo").Select(g=>g.Key).ToHashSet();

    public List<Plan> Scan(Settings s, bool managed=false)
    {
        Guard.Check(s);
        using var root=Native.Open(s.Source,directory:true);
        var excluded=Exceptions(History());
        var revision=s.Revision();
        var list=new List<Plan>();
        foreach(var path in Directory.EnumerateFiles(s.Source))
        {
            var row=Preview(s,path,null,revision);
            if(row.Status=="Ready" && excluded.Contains(row.Identity))
                row=row with { Status="Keep",Reason="已撤销，托管会跳过。选择分类可再次归档",Target=null };
            list.Add(row);
        }
        return list.OrderBy(x=>x.Status switch{"Ready"=>0,"Conflict"=>1,"Keep"=>2,_=>3}).ThenBy(x=>x.Name).ToList();
    }
    public Plan Preview(Settings s,string source,string? manual=null,string? revision=null)
    {
        var name=Path.GetFileName(source);
        Plan Skip(string why)=>new(source,null,why,"Skip");
        try
        {
            if(!Guard.Same(Path.GetDirectoryName(source)??"",s.Source))return Skip("来源不在已选目录的顶层");
            if((Reserved(source)??Guard.Unsafe(source)??Protection.FileBlock(source,File.GetAttributes(source))) is string issue)return Skip(issue);
            if(Naming.Temporary(name))return Skip("临时文件、下载中或快捷方式");
            var (code,reason)=Naming.Parse(name);
            var multi=manual==null?NumberPath.Read(name):null;
            code=manual??multi?.Code??code;
            var rule=s.Rules.SingleOrDefault(r=>r.Code==code);
            using var handle=Native.Open(source);
            var (id,stamp)=Native.Identify(handle);
            Plan Row(string? dest,string why,string status)=>new(source,dest,why,status,id,stamp,revision??s.Revision(),manual);
            if(code==null)return Row(null,reason,"Keep");
            if(rule==null&&multi!=null&&s.FollowTree)
            {
                var resolved=multi.Resolve(s);
                if(resolved.Target==null)return Row(null,resolved.Reason,"Keep");
                rule=resolved.Target;
            }
            if(rule==null||!rule.Enabled)return Row(null,rule==null?$"没有编号 {code} 的分类":$"{code} 已停用","Keep");
            var target=Path.Combine(rule.Folder,name);
            if((Reserved(target)??Guard.Pair(s.Source,rule.Folder,true)??Guard.Inspect(rule.Folder,true)) is string bad)return Skip(bad);
            if(File.Exists(target)||Directory.Exists(target))return Row(target,"已有同名项目，不覆盖 · "+target,"Conflict");
            return Row(target,$"{(!Guard.Same(source[..3],target[..3])?"跨盘校验 · ":"")}{(manual==null?"匹配":"手动选择")} {rule.Code} · {rule.Title}，保留原名","Ready");
        }
        catch(Exception e){return Skip(Guard.Describe(e));}
    }

    public List<Entry> Execute(Settings s,IEnumerable<Plan> selected,bool auto=false, CancellationToken stop=default,IProgress<string>? progress=null)
    {
        lock(gate)
        {
            Guard.Check(s);
            var revision=s.Revision();
            if(profile.Load()?.Revision()!=revision)throw new IOException("规则已改变，请保存并重新预览");
            var batch=Guid.NewGuid();
            var results=new List<Entry>();
            var history=History();
            var excluded=Exceptions(history);
            foreach(var p in selected.Where(x=>x.Status=="Ready").DistinctBy(x=>x.Source,StringComparer.OrdinalIgnoreCase))
            {
                if(stop.IsCancellationRequested)break;
                var intent=new Entry(Guid.NewGuid(),batch,auto?"Auto":"Move",p.Source,p.Target??"",p.Identity,
                    "Pending","等待移动",DateTime.Now,null);
                var now=Preview(s,p.Source,p.Manual);
                if(now!=p||p.Revision!=revision||p.Target==null||auto&&(p.Manual!=null||excluded.Contains(p.Identity))||
                    history.Any(x=>(x.Identity==p.Identity||x.BeforeId==p.Identity) && x.State is "Review" or "Pending"))
                {
                    results.Add(intent with {State="Failed",Message=now.Status=="Ready"?
                        "身份、版本、规则或授权已变化，或存在未核对记录，请重新预览":now.Reason});
                    continue;
                }
                results.Add(Transfer(intent,p.Stamp,false,stop,progress));
            }
            return results;
        }
    }

    public List<Entry> Undo(Guid id,bool batch=false,CancellationToken token=default,IProgress<string>? progress=null)
    {
        lock(gate)
        {
            var all=History();
            var chosen=all.Single(x=>x.Id==id);
            if(chosen.Kind=="Undo"||chosen.State!="Done")throw new IOException("请选择已成功的归档记录");
            var undoBatch=Guid.NewGuid();
            var results=new List<Entry>();
            foreach(var e in all.Where(x=>x.Kind!="Undo"&&x.State=="Done"&&(batch?x.Batch==chosen.Batch:x.Id==id)))
            {
                if(token.IsCancellationRequested)break;
                var current=e.Identity;
                var digest=e.TreeDigest;
                foreach(var step in all.Where(x=>x.State=="Done"&&x.Time>e.Time).OrderBy(x=>x.Time))
                {
                    if(step.BeforeId!=current)continue;
                    current=step.Identity;digest=step.TreeDigest;
                }
                var intent=new Entry(Guid.NewGuid(),undoBatch,"Undo",e.Target,e.Source,current,"Pending","等待撤销",DateTime.Now,e.Id)
                    {FolderMove=e.FolderMove,TreeDigest=digest};
                if(all.Any(x=>x.Parent==e.Id&&x.State=="Done")||
                    all.Any(x=>(x.Identity==current||x.BeforeId==current||x.BeforeId==e.Identity)&&(x.State is "Review" or "Pending"||x.State=="Done"&&x.Time>e.Time&&x.Kind!="Undo"&&!all.Any(u=>u.Parent==x.Id&&u.State=="Done"))))
                    results.Add(intent with {State="Failed",Message="已撤销或已有更新记录，请核对最近去向"});
                else results.Add(Transfer(intent,null,e.Kind is "Manual" or "Rename",token,progress));
            }
            return results;
        }
    }
    // Persist the intent before creating directories. If saving the result fails,
    // leave Pending on disk; recovery only observes, never replays a rename.
    Entry Transfer(Entry e,string? stamp,bool manual=false,CancellationToken token=default,IProgress<string>? progress=null)
    {
        e=e with{VerifiedCopy=!Guard.Same(e.Source[..3],e.Target[..3])};
        profile.Log.Save(e);
        Entry end;
        var leases=new Stack<SafeFileHandle>();
        try
        {
            string from=Path.GetDirectoryName(e.Source)!,to=Path.GetDirectoryName(e.Target)!;
            if(!manual&&Guard.Pair(from,to,true) is string invalid)throw new IOException(invalid);
            if((Reserved(e.Source)??Reserved(e.Target)??Guard.Unsafe(e.Source)??Protection.FileBlock(e.Source,File.GetAttributes(e.Source))??Guard.Inspect(to,!manual&&e.Kind!="Undo")??Protection.SystemPath(e.Target)) is string bad)
                throw new IOException(bad);
            if(!manual&&Path.GetFileName(e.Target)!=Path.GetFileName(e.Source))throw new IOException("文件名发生变化");
            void Pin(string path,bool create)
            {
                var cur=path[..3];
                foreach(var part in Path.TrimEndingDirectorySeparator(path)[3..].Split('\\'))
                {
                    cur=Path.Combine(cur,part);
                    if(create&&!Directory.Exists(cur))Directory.CreateDirectory(cur);
                    leases.Push(Native.Open(cur,directory:true));
                    if(Guard.AttributesIssue(File.GetAttributes(cur)) is string problem)throw new IOException(problem);
                }
            }
            Pin(from,false);
            if(e.FolderMove||e.VerifiedCopy)
            {
                if(Guard.Under(e.Target,e.Source))throw new IOException("不能移入自身或子目录");
                Pin(to,!manual&&e.Kind!="Undo");
                if(File.Exists(e.Target)||Directory.Exists(e.Target))throw new IOException("目标已存在，不合并、不覆盖 · "+e.Target);
                end=MoveTree(e,stamp,token,progress);
            }
            else
            {
            using var handle=Native.Open(e.Source,true);
            var actual=Native.Identify(handle);
            if(actual.Id!=e.Identity||stamp!=null&&actual.Stamp!=stamp)throw new IOException("文件身份或内容已变化，保留原位");
            Pin(to,!manual&&e.Kind!="Undo");
            if(File.Exists(e.Target)||Directory.Exists(e.Target))throw new IOException("已有同名项目，未覆盖 · "+e.Target);
            Native.Rename(handle,e.Target);
            end=e with {State="Done",Message=e.Kind=="Undo"?"已移回原位，托管将跳过":e.Kind=="Rename"?"已重命名，保留原扩展名":"已保留原名移入目标目录"};
            }
        }
        catch(Exception ex){ end=e with {State="Failed",Message=Guard.Describe(ex)}; }
        finally{while(leases.Count>0)leases.Pop().Dispose();}
        profile.Log.Save(end);
        return end;
    }

    public List<Entry> Recover()
    {
        lock(gate)
        {
            var result=new List<Entry>();
            foreach(var e in History().Where(x=>x.State is "Pending" or "Review"))
            {
                if(e.VerifiedCopy)
                {
                    var check=e with{State="Review",Message=e.State=="Review"?e.Message:"跨盘操作中断，请人工核对两端。"+e.Message};
                    profile.Log.Save(check);result.Add(check);continue;
                }
                string? Probe(string p)
                {
                    try
                    {
                        if(Guard.Syntax(p)!=null||Guard.Inspect(Path.GetDirectoryName(p)!,true)!=null)return "?";
                        if(Guard.Unsafe(p)!=null)
                        {
                            try{ File.GetAttributes(p);return "?"; }
                            catch(FileNotFoundException){return null;}
                            catch(DirectoryNotFoundException){return null;}
                        }
                        using var file=Native.Open(p,directory:e.FolderMove);if(e.FolderMove)return Native.FolderInfo(file).Id;
                        return Native.Identify(file).Id;
                    }
                    catch{return "?";}
                }
                var a=Probe(e.Source); var b=Probe(e.Target);
                var end=a==null&&b==e.Identity ? e with {State="Done",Message="重启核对，已在目标位置"}:
                    a==e.Identity&&b==null ? e with {State="Failed",Message="重启核对，仍在原位"}:
                    e with {State="Review",Message="请人工检查两端，未执行任何移动"};
                profile.Log.Save(end);
                result.Add(end);
            }
            return result;
        }
    }
}



