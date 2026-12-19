using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;

namespace Harbor;

public record DeskItem(string FullPath,bool IsFolder,string? Block,string Identity,string Stamp,long Length,DateTime Modified)
{
    public string Name=>Path.GetFileName(FullPath);
    public bool Editable=>Block==null;
    public string Status=>Block==null?(IsFolder?"可进入":"可整理"):"已保护";
    public string Hint=>Block??(IsFolder?"双击进入，或选中后移动、改名":"可重命名、移动或加入新分组");
    public string Kind=>Block?.StartsWith("系统文件 ·")==true||Block!=null&&new[]{".sys",".dll",".drv",".efi"}.Contains(Path.GetExtension(Name),StringComparer.OrdinalIgnoreCase)||
        Name.Equals("desktop.ini",StringComparison.OrdinalIgnoreCase)||Name.Equals("thumbs.db",StringComparison.OrdinalIgnoreCase)
        ?"系统文件":Labels.Describe(Name,IsFolder).Kind;
    public string Hue=>IsFolder?"#E6A535":Labels.Describe(Name,false).Hex;
    public string Glyph=>Block!=null?"\uE72E":IsFolder?"\uE8D5":Kind switch {"图片"=>"\uEB9F","视频"=>"\uE714","表格"=>"\uE80A","代码"=>"\uE943","音频"=>"\uE8D6","压缩包"=>"\uE7B8","PDF"=>"\uEA90","演示"=>"\uE7F4",_=>"\uE8A5"};
    public string Size=>Length<0?"—":Length<1024?$"{Length} B":Length<1048576?$"{Length/1024.0:0.#} KB":Length<1073741824?$"{Length/1048576.0:0.#} MB":$"{Length/1073741824.0:0.##} GB";
    public string When=>Modified==default?"—":Modified.ToString("yyyy-MM-dd  HH:mm");
}

public static class Protection
{
    static readonly string[] protectedRoots=new[]{
        Environment.SpecialFolder.Windows,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.CommonApplicationData,Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolder.ApplicationData,Environment.SpecialFolder.System,Environment.SpecialFolder.SystemX86
    }.Select(x=>Environment.GetFolderPath(x)).Where(x=>x.Length>=4).ToArray();
    public static string? SystemPath(string path)
    {
        if(path.Length<4)return null;
        if(path.Split('\\').Any(n=>n.StartsWith(".guiyu-",StringComparison.OrdinalIgnoreCase)&&n.EndsWith(".partial-copy",StringComparison.OrdinalIgnoreCase)))
            return "未完成的跨盘副本，请按记录核对";
        string driveRoot=path[3..].Split('\\')[0];
        if(protectedRoots.Any(r=>Guard.Under(path,r))||
            new[]{"Windows","Program Files","Program Files (x86)","ProgramData","Recovery","System Volume Information","$Recycle.Bin","Boot","EFI","WindowsApps"}.Contains(driveRoot,StringComparer.OrdinalIgnoreCase))
            return "系统或应用目录，仅保护显示";
        var name=Path.GetFileName(path);
        if(new[]{"desktop.ini","thumbs.db","bootmgr","ntldr","boot.ini","autorun.inf","ntuser.dat","iconcache.db"}.Contains(name,StringComparer.OrdinalIgnoreCase)||
           new[]{".sys",".dll",".drv",".efi",".ocx",".cpl",".scr",".lnk",".url",".exe",".msi",".bat",".cmd",".ps1",".vbs",".js",".com",".msc",".pif",".reg",".hta",".msix",".msp"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase))
            return "系统文件、程序或快捷方式，禁止移动和改名";
        return null;
    }
    public static string? FileBlock(string path,FileAttributes attrs)
    {
        if(attrs.HasFlag(FileAttributes.System))return "系统文件 · 禁止操作";
        if(attrs.HasFlag(FileAttributes.Hidden))return "隐藏项目 · 禁止操作";
        if(!attrs.HasFlag(FileAttributes.Directory)&&attrs.HasFlag(FileAttributes.ReadOnly))return "只读文件 · 禁止操作";
        return Guard.AttributesIssue(attrs)??SystemPath(path)??(Naming.Temporary(Path.GetFileName(path))?"临时或下载中的文件":null);
    }
}

public sealed partial class Engine
{
    string? Reserved(string path)=>Guard.Under(path,profile.Home)||(Guard.Under(path,AppContext.BaseDirectory)&&!Guard.Under(profile.Home,Path.Combine(AppContext.BaseDirectory,"本地数据","样例")))?"归屿程序或记录目录":null;
    void CheckDirectory(string path)
    {
        if((Reserved(path)??Guard.Unsafe(path)) is string why)throw new IOException(why);
        if(!Directory.Exists(path))throw new IOException("找不到文件夹，请刷新");
    }
    DeskItem InspectItem(string path)
    {
        DateTime time=default;
        bool dir=false;
        long size=-1;
        DeskItem Block(string reason)=>new(path,dir,reason,"","",size,time);
        try
        {
            var attrs=File.GetAttributes(path);
            dir=attrs.HasFlag(FileAttributes.Directory);
            if((Protection.FileBlock(path,attrs)??Reserved(path)??Guard.Unsafe(path)) is string issue)return Block(issue);
            time=File.GetLastWriteTime(path);
            if(dir)
            {
                using var folder=Native.Open(path,directory:true);
                var info=Native.FolderInfo(folder);
                return new(path,true,null,info.Id,info.Stamp,size,time);
            }
            size=new FileInfo(path).Length;
            using var handle=Native.Open(path);
            var (identity,stamp)=Native.Identify(handle);
            return new(path,false,null,identity,stamp,size,time);
        }
        catch(Exception e){return Block(Guard.Describe(e));}
    }
    public List<DeskItem> Browse(string folder)
    {
        CheckDirectory(folder);
        using var pin=Native.Open(folder,directory:true);
        return Directory.EnumerateFileSystemEntries(folder).Select(InspectItem)
            .OrderByDescending(i=>i.IsFolder).ThenBy(i=>i.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateDirectoryW(string path,nint security);
    public string CreateGroup(string folder,string name)
    {
        lock(gate)
        {
            CheckDirectory(folder);
            if(NameCheck.Error(name) is string why)throw new IOException(why);
            var dest=Path.Combine(folder,name);
            if((Reserved(dest)??Guard.Inspect(dest,true)) is string error)throw new IOException(error);
            using var pin=Native.Open(folder,directory:true);
            if(!CreateDirectoryW(dest,0))throw new Win32Exception(Marshal.GetLastWin32Error());
            return dest;
        }
    }
    public List<Entry> Organize(string folder,IEnumerable<DeskItem> selection,string destination,string? rename=null,CancellationToken token=default,IProgress<string>? progress=null)
    {
        lock(gate)
        {
            CheckDirectory(folder);CheckDirectory(destination);
            if(rename==null&&Guard.Same(folder,destination))throw new IOException("请选择另一个目标文件夹");
            var items=selection.DistinctBy(x=>x.FullPath,StringComparer.OrdinalIgnoreCase).ToList();
            if(items.Count==0)throw new IOException("请先选中文件");
            if(items.Any(i=>!i.Editable||!Guard.Same(Path.GetDirectoryName(i.FullPath)!,folder)))throw new IOException("选区包含受保护项或其他位置的文件。请重新选择。");
            if(rename!=null)
            {
                if(!Guard.Same(folder,destination)||items.Count!=1)throw new IOException("每次只能在原目录重命名一项");
                if(NameCheck.Error(rename) is string reason)throw new IOException(reason);
                if(!items[0].IsFolder&&(!String.Equals(Path.GetExtension(items[0].Name),Path.GetExtension(rename),StringComparison.OrdinalIgnoreCase)||
                   string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(rename))))throw new IOException("请保留原扩展名并填写文件名");
            }
            if(items.Any(i=>i.IsFolder&&Guard.Under(destination,i.FullPath)))throw new IOException("不能移入自身或自己的子目录");
            var history=History();
            Guid batch=Guid.NewGuid();
            List<Entry> results=[];
            foreach(var item in items)
            {
                if(token.IsCancellationRequested)break;var target=Path.Combine(destination,rename??item.Name);
                var e=new Entry(Guid.NewGuid(),batch,rename==null?"Manual":"Rename",item.FullPath,target,item.Identity,"Pending","等待处理",DateTime.Now,null){FolderMove=item.IsFolder};
                var now=InspectItem(item.FullPath);
                string? why=now.Block??Protection.SystemPath(target)??Guard.Syntax(target)??Reserved(target);
                if(Naming.Temporary(Path.GetFileName(target)))why="请勿使用临时文件名";
                if(now.IsFolder!=item.IsFolder||now.Identity!=item.Identity||now.Stamp!=item.Stamp)why??="文件已变化，请刷新";
                if(history.Any(x=>x.Identity==e.Identity&&x.State is "Review" or "Pending"))why="有待核对的中断记录";
                if(why!=null)results.Add(e with {State="Failed",Message=why});
                else results.Add(Transfer(e,item.Stamp,true,token,progress));
            }
            return results;
        }
    }
}


