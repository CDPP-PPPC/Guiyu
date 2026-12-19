namespace Harbor;

// A paused or restarted session never resumes implicitly. Existing files at
// activation are reserved for explicit preview, including any locked files.
public sealed class MonitorLoop(Engine engine)
{
    readonly Stability stable=new();
    readonly HashSet<string> baseline=new(StringComparer.OrdinalIgnoreCase);
    CancellationTokenSource? session;
    string version="";
    public string? LatestIssue { get; private set; }
    public bool Active=>session is {IsCancellationRequested:false};
    public void Start(Settings s)
    {
        Pause();
        stable.Reset();baseline.Clear();
        foreach(var p in engine.Scan(s))baseline.Add(p.Source);
        version=s.Revision();
        session=new();
    }
    public void Pause()=>session?.Cancel();
    public List<Entry> Poll(Settings s)
    {
        if(session==null||!Active)return [];
        var token=session.Token;
        if(version!=s.Revision()){Pause();throw new IOException("规则已变，托管已暂停");}
        var files=engine.Scan(s);
        baseline.IntersectWith(files.Select(p=>p.Source));
        var issue=files.FirstOrDefault(p=>!baseline.Contains(p.Source)&&p.Status is "Conflict" or "Skip");
        LatestIssue=issue==null?null:$"托管未移动 {issue.Name} · {issue.Reason}。暂停并预览可查看详情。";
        var due=stable.Tick(files,baseline);
        return due.Count==0||token.IsCancellationRequested?[]:engine.Execute(s,due,true,token);
    }
}