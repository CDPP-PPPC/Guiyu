using System.Text.Json;
using System.Security.Cryptography;
using System.Text;

namespace Harbor;

public record Rule(string Code,string Title,string Folder,bool Enabled=true)
{
    public string EnabledLabel => Enabled?"启用":"停用";
    public override string ToString() => $"{Code}  {Title}   ·   {Folder}";
}
public record Settings(string Source, Rule[] Rules, string[] Maps)
{
    public bool FollowTree {get;init;}
    public bool CreateBranches {get;init;}
    public static Rule[] Defaults(string root) => new[]{"学习","工作","项目","生活"}
        .Select((title,i)=>new Rule($"0{i+1}",title,Path.Combine(root,title))).ToArray();

    public string Revision() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new {Source,Rules,FollowTree,CreateBranches}))));
    public IEnumerable<string> Places() => new[]{Source}.Concat(Maps).Concat(Rules.Where(r=>r.Enabled)
        .Select(r=>r.Folder)).Where(s=>!string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase);
}
public record Plan(string Source,string? Target,string Reason,string Status,
    string Identity="", string Stamp="",string Revision="",string? Manual=null)
{
    public string Name => Path.GetFileName(Source);
    public string Folder => Path.GetDirectoryName(Source)??"";
    public string Destination => Target==null?"留在原处":Path.GetDirectoryName(Target)??"";
    static string Compact(string path)=>path.Length>23?path[..3]+"…\\"+Path.GetFileName(path):path;
    public string ShortFolder=>Compact(Folder);
    public string ShortTarget=>Compact(Destination);
    public string Label => Status switch {"Ready"=>"可归档","Conflict"=>"需确认","Skip"=>"已跳过",_=>"保持原样"};
}
public record Item(string FullPath,long Size,DateTime Modified);
public record Duplicate(string Group,Item File);
public record Listing(List<Item> Files,List<string> Errors);
public record Entry(Guid Id,Guid Batch,string Kind,string Source,string Target,string Identity,
    string State,string Message,DateTime Time,Guid? Parent)
{
    public bool FolderMove {get;init;}
    public bool VerifiedCopy {get;init;}
    public string? BeforeId {get;init;}
    public string? TreeDigest {get;init;}
    public string? Staging {get;init;}
    public string Action => Kind=="Undo"?"撤销":VerifiedCopy?"跨盘":Kind=="Auto"?"托管":Kind=="Manual"?"移动":Kind=="Rename"?"改名":"归档";
    public string Result => State switch {"Done"=>"成功","Failed"=>"未移动","Review"=>"人工核对",_=>"待恢复"};
    public string Name => Path.GetFileName(Source);
    public string BatchText => Batch.ToString("N")[..8];
}

public sealed class Profile : IDisposable
{
    readonly FileStream mutex;
    readonly string path;
    public string Home { get; }
    public Journal Log { get; }
    public Profile(string home)
    {
        Home = Path.GetFullPath(home);
        Directory.CreateDirectory(Home);
        mutex = new FileStream(Path.Combine(Home,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        path = Path.Combine(Home,"settings.json");
        Log = new Journal(Path.Combine(Home,"history"));
    }
    public Settings? Load() => !File.Exists(path)?null:
        JsonSerializer.Deserialize<Settings>(File.ReadAllText(path))??throw new InvalidDataException("设置损坏，请先检查数据目录。");
    public void Store(Settings settings)
    {
        Guard.Check(settings);
        if(Guard.Under(settings.Source,Home)||settings.Rules.Any(r=>r.Enabled&&Guard.Under(r.Folder,Home)))
            throw new IOException("不能使用应用的数据目录作为来源或去向。");
        Write(settings);
    }
    public void StoreMappings(string[] maps)
    {
        foreach(string m in maps)if(Guard.Syntax(m) is string why)throw new IOException(why);
        Write((Load()??new Settings("",[],[])) with {Maps=maps});
    }
    void Write(Settings settings)
    {
        var tmp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        using(var f = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            JsonSerializer.Serialize(f,settings,new JsonSerializerOptions { WriteIndented=true });
            f.Flush(true);
        }
        File.Move(tmp,path,true);
    }
    public void Dispose()=>mutex.Dispose();
}


