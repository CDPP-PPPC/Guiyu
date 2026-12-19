using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Text.RegularExpressions;

namespace Harbor;

public static class Guard
{
    public static bool Same(string a,string b)=>StringComparer.OrdinalIgnoreCase.Equals(Path.TrimEndingDirectorySeparator(a),Path.TrimEndingDirectorySeparator(b));
    public static bool Under(string path,string root)=>Same(path,root)||path.StartsWith(Path.TrimEndingDirectorySeparator(root)+@"\",StringComparison.OrdinalIgnoreCase);
    public static string? AttributesIssue(FileAttributes a)
    {
        if (((int)a & (0x1000|0x40000|0x400000|0x100000))!=0) return "云端占位或离线项目，未读取";
        if ((a & FileAttributes.ReparsePoint)!=0) return "链接、挂载点或云端项目，已跳过";
        if ((a & (FileAttributes.System|FileAttributes.Hidden|FileAttributes.Temporary))!=0) return "系统、隐藏或临时项目";
        return null;
    }
    public static string? Syntax(string path)
    {
        if (string.IsNullOrWhiteSpace(path)||path.Length<4||!char.IsAsciiLetter(path[0])||
            path[1]!=':'||path[2]!='\\'||path.Contains('/')||!Path.IsPathFullyQualified(path))
            return "请选择本机磁盘上的完整子目录，暂不支持网络路径或整盘";
        foreach (var part in Path.TrimEndingDirectorySeparator(path)[3..].Split('\\'))
        {
            if(part.Length==0 || part.EndsWith(' ')||part.EndsWith('.')||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
                Regex.IsMatch(part,@"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(\.|$)",RegexOptions.IgnoreCase))
                return "路径包含越界或无效的名称";
            if (Regex.IsMatch(part,@"^(OneDrive($|[ -])|Dropbox($|[ -])|iCloudDrive$|Google Drive$|百度网盘同步空间$)",RegexOptions.IgnoreCase))
                return "同步目录可能影响云端，试用版暂不处理";
        }
        foreach (var variable in new[]{"OneDrive","OneDriveConsumer","OneDriveCommercial"})
            if(Environment.GetEnvironmentVariable(variable) is { Length: > 3 } root && Under(path,root))return "OneDrive 同步位置暂不支持";
        return null;
    }
    public static string? Unsafe(string path)=>Inspect(path,false);
    public static string? Inspect(string path,bool allowNew)
    {
        try
        {
            if((Syntax(path)??Protection.SystemPath(path)) is string invalid)return invalid;
            var drive=new DriveInfo(path[..3]);
            if (drive.DriveType!=DriveType.Fixed || drive.DriveFormat!="NTFS")return "仅支持本机固定 NTFS 磁盘";
            string current=path[..3];
            foreach(var part in Path.TrimEndingDirectorySeparator(path)[3..].Split('\\'))
            {
                current=Path.Combine(current,part);
                var attrs=File.GetAttributes(current);
                if(AttributesIssue(attrs) is string problem)return problem+" · "+current;
                if(!Same(current,path)&&!attrs.HasFlag(FileAttributes.Directory))return "上级路径不是文件夹";
            }
            return null;
        }
        catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException)
        { return allowNew?null:"位置不存在 · "+path; }
        catch(Exception e){return Describe(e);}
    }
    public static string Describe(Exception e) => e switch {
        UnauthorizedAccessException=>"没有访问权限 · "+e.Message,
        IOException io when (io.HResult & 65535) is 32 or 33=>"文件正在使用或写入，请关闭后重新预览",
        Win32Exception we when we.NativeErrorCode is 32 or 33=>"文件正在使用或写入，请关闭后重新预览",
        Win32Exception we when we.NativeErrorCode is 183 or 80=>"已有同名项目，未覆盖",
        _=>e.Message
    };
    public static string? Pair(string source,string target,bool allowCopy=false)
    {
        if(Syntax(source) is string a)return a;
        if(Syntax(target) is string b)return b;
        if(!allowCopy&&!Same(source[..3],target[..3]))return "跨卷移动暂不支持，请改用同一磁盘";
        if(Under(target,source)||Under(source,target))return "来源与目标不能相同或相互包含，以免循环";
        return null;
    }
    public static void Check(Settings s)
    {
        if(Unsafe(s.Source) is string a)throw new IOException(a);
        if(!Directory.Exists(s.Source))throw new IOException("请先选择已有的来源目录");
        var seen=new Dictionary<string,string>();
        foreach(var r in s.Rules)
        {
            if(!NumberPath.Valid(r.Code)||string.IsNullOrWhiteSpace(r.Title))throw new IOException("编号每级两位数字，以短横线分隔，最多六级。请填写分类名称。");
            if(!seen.TryAdd(r.Code,r.Title))throw new IOException($"编号 {r.Code} 已由「{seen[r.Code]}」占用");
            if(!r.Enabled)continue;
            string? issue=Pair(s.Source,r.Folder,true)??Inspect(r.Folder,true);
            if(issue!=null||File.Exists(r.Folder))throw new IOException(r.Code+" · "+(issue??"目标是文件，请改选文件夹"));
        }
    }
}

// Use an exclusive source handle through the final identity check and rename.
// FILE_RENAME_INFO.ReplaceIfExists is always zero. No copy/delete fallback.
internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public uint Attributes;
        public FileTimeParts Created, Accessed, Written;
        public uint Volume, SizeHigh,SizeLow,Links,IdHigh,IdLow;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct FileTimeParts { public uint Low,High; public override string ToString()=>$"{High:X8}{Low:X8}"; }
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string name,uint access,uint share,nint sa,int creation,uint flags,nint template);
    [DllImport("kernel32",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle,out Info info);
    [DllImport("kernel32",SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle handle,int kind,byte[] data,int length);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle,System.Text.StringBuilder path,uint size,uint flags);
    public static SafeFileHandle Open(string path,bool move=false,bool directory=false)
    {
        var h=CreateFileW(path,directory?(move?0x10080u:0x80u):move?0x80010000u:0x80000000u,directory?3u:0u,0,3,directory?0x02200000u:0x00200000u,0);
        if(h.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var name=new System.Text.StringBuilder(32768);
            var count=GetFinalPathNameByHandleW(h,name,(uint)name.Capacity,0);
            if(count==0||count>=name.Capacity||!Guard.Same(name.ToString(),@"\\?\"+path))
                throw new IOException("路径含别名或已重定向，请重新选择实际目录");
            return h;
        }
        catch{h.Dispose();throw;}
    }
    public static (string Id,string Stamp) Identify(SafeFileHandle h)
    {
        if(!GetFileInformationByHandle(h,out var i))throw new Win32Exception(Marshal.GetLastWin32Error());
        if(i.Links!=1||((FileAttributes)i.Attributes).HasFlag(FileAttributes.Directory))throw new IOException("仅处理普通单链接文件");
        if(((FileAttributes)i.Attributes).HasFlag(FileAttributes.ReadOnly))throw new IOException("只读文件，禁止操作");
        if(Guard.AttributesIssue((FileAttributes)i.Attributes) is string issue)throw new IOException(issue);
        return ($"{i.Volume:X8}-{i.IdHigh:X8}{i.IdLow:X8}-{i.Created}",$"{i.Written}-{i.SizeHigh:X8}{i.SizeLow:X8}");
    }
    public static void Rename(SafeFileHandle handle,string target)
    {
        var bytes=System.Text.Encoding.Unicode.GetBytes(target);
        int offset=IntPtr.Size*2;
        byte[] data=new byte[offset+4+bytes.Length+2];
        BitConverter.GetBytes(bytes.Length).CopyTo(data,offset);
        bytes.CopyTo(data,offset+4);
        if(!SetFileInformationByHandle(handle,3,data,data.Length))throw new Win32Exception(Marshal.GetLastWin32Error());
    }
}


