using System.Text.RegularExpressions;
namespace Harbor;

// The text keeps leading zeros. A single component is scoped to its parent.
public sealed record NumberPath
{
    public string Code { get; }
    private NumberPath(string code)=>Code=code;
    public static bool Valid(string code)=>Regex.IsMatch(code,@"\A[0-9]{2}(?:-[0-9]{2}){0,5}\z");
    public static NumberPath? Read(string name)
    {
        if(Naming.Temporary(name)||name.IndexOfAny(['\\','/'])>=0)return null;
        var stem=Path.GetFileNameWithoutExtension(name);
        var m=Regex.Match(stem,@"\A(?<code>[0-9]{2}(?:-[0-9]{2}){1,5})-(?<title>.+)\z");
        if(!m.Success)return null;
        var body=m.Groups["title"].Value.Trim();
        if(body.Length==0||char.IsDigit(body[0])||body[0]=='-')return null;
        return new(m.Groups["code"].Value);
    }
    public static string? Prefix(string label)
    {
        if(label.Length<2||!char.IsAsciiDigit(label[0])||!char.IsAsciiDigit(label[1]))return null;
        if(label.Length==2)return label;
        if(char.IsDigit(label[2])||label[2] is '月' or '日' or '号')return null;
        var rest=label[2..].TrimStart(' ','-','_','.');
        return rest.Length>0&&char.IsLetter(rest[0])?label[..2]:null;
    }
    public (Rule? Target,string Reason) Resolve(Settings s)
    {
        var parts=Code.Split('-');
        var parent=s.Rules.Where(r=>Code.StartsWith(r.Code+"-",StringComparison.Ordinal)).OrderByDescending(r=>r.Code.Length).FirstOrDefault();
        if(parent is null||!parent.Enabled)return (null,"父级编号不存在或已停用");
        var current=parent.Folder;
        for(int i=parent.Code.Split('-').Length;i<parts.Length;i++)
        {
            if(Guard.Inspect(current,true) is string issue)return(null,issue);
            var children=Directory.Exists(current)?StorageSpace.Children(current,parts[i]).Take(2).ToArray():[];
            if(children.Length>1)return(null,$"同一层有多个 {parts[i]}，请手动设置完整编号 {Code}");
            if(children.Length==0&&!s.CreateBranches)return(null,$"找不到子目录 {parts[i]}，请确认编号");
            current=children.Length==1?children[0]:Path.Combine(current,parts[i]);
        }
        return (new Rule(Code,Path.GetFileName(current),current),"");
    }
}

public sealed record StorageSpace(string Root,Settings Config,string[] Warnings)
{
    public static IEnumerable<string> Children(string parent,string? code=null)
    {
        foreach(var dir in Directory.EnumerateDirectories(parent)){
            var n=NumberPath.Prefix(Path.GetFileName(dir));
            if(n!=null&&(code==null||code==n))yield return dir;
        }
    }
    public static StorageSpace Propose(string root,bool create)
    {
        root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var volume=Path.GetPathRoot(root)!;
        var drive=new DriveInfo(volume);
        if(drive.DriveType!=DriveType.Fixed||drive.DriveFormat!="NTFS"||!Directory.Exists(root))
            throw new IOException("选择本地固定 NTFS 磁盘或其中已有的文件夹。");
        if(root.Length!=3&&Guard.Unsafe(root) is string error)throw new IOException(error);
        List<Rule> rules=[]; List<string> issues=[];
        var source=Path.Combine(root,"归屿收件箱");
        if(Guard.Inspect(source,true) is string err)throw new IOException(err);
        if(File.Exists(source))throw new IOException("收件箱位置已被文件占用。");
        foreach(var g in Children(root).GroupBy(d=>NumberPath.Prefix(Path.GetFileName(d))!).OrderBy(g=>g.Key)){
            if(g.Count()!=1){issues.Add($"{g.Key} 有多个同号目录，已跳过。可在编号设置中手动指定。");continue;}
            var folder=g.Single();
            if(Guard.Unsafe(folder)!=null){issues.Add(g.Key+" 不可用，已跳过");continue;}
            rules.Add(new Rule(g.Key,Path.GetFileName(folder),folder));
        }
        if(rules.Count==0){
            if(issues.Count>0)throw new IOException(string.Join("\n",issues));
            rules.AddRange(Settings.Defaults(root).Select(r=>r with{Folder=Path.Combine(root,r.Code+"-"+r.Title)}));
        }
        return new(root,new Settings(source,rules.ToArray(),[]){FollowTree=true,CreateBranches=create},issues.ToArray());
    }
    public void Accept(Profile profile)
    {
        if(Guard.Inspect(Config.Source,true) is string issue)throw new IOException(issue);
        Directory.CreateDirectory(Config.Source);
        profile.Store(Config);
    }
}
