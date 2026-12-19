using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;

namespace Harbor;

internal static partial class Native
{
    public static (string Id,string Stamp) FolderInfo(SafeFileHandle h)
    {
        if(!GetFileInformationByHandle(h,out var i))throw new Win32Exception(Marshal.GetLastWin32Error());
        if(((FileAttributes)i.Attributes & FileAttributes.Directory)==0)throw new IOException("目录身份已变");
        if(Guard.AttributesIssue((FileAttributes)i.Attributes) is string reason)throw new IOException(reason);
        return ($"D-{i.Volume:X8}-{i.IdHigh:X8}{i.IdLow:X8}-{i.Created}",i.Written.ToString());
    }

    // Never remove by path. Only mark the very handle used to verify the source.
    public static void Retire(SafeFileHandle h)
    {
        if(!SetFileInformationByHandle(h,4,[1,0,0,0],4))throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct StreamName
    {
        public long Length;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=296)] public string Name;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint FindFirstStreamW(string file,int info,out StreamName stream,int flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool FindNextStreamW(nint search,out StreamName stream);
    [DllImport("kernel32.dll")] static extern bool FindClose(nint search);
    public static void SingleStream(string path)
    {
        var search=FindFirstStreamW(path,0,out var stream,0);
        if(search!=-1)
        {
            try
            {
                do
                {
                    if(stream.Name!="::$DATA")throw new IOException($"含附加数据流，跨盘保留原件 · {path}");
                }while(FindNextStreamW(search,out stream));
                if(Marshal.GetLastWin32Error()!=38)throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally{FindClose(search);}
        }
        else if(Marshal.GetLastWin32Error()!=38)throw new Win32Exception(Marshal.GetLastWin32Error());
    }
}

public sealed partial class Engine
{
    sealed record Part(string PathName,string Relative,bool Folder,string Id,string Stamp,long Size,DateTime Time,SafeFileHandle Handle)
    {
        public string? Hash {get;set;}
        public FileStream Reader()=>new(new SafeFileHandle(Handle.DangerousGetHandle(),false),FileAccess.Read);
    }
    sealed class Bundle:IDisposable
    {
        public List<Part> Items {get;}=[];
        public void Dispose(){foreach(var item in Items.AsEnumerable().Reverse())item.Handle.Dispose();}
        public string Signature()=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join("\n",Items.Select(p=>p.Relative+"|"+p.Id)))));
        public void Unchanged()
        {
            foreach(var p in Items)
            {
                var now=p.Folder?Native.FolderInfo(p.Handle):Native.Identify(p.Handle);
                if(now.Id!=p.Id||now.Stamp!=p.Stamp)throw new IOException("核对期间内容变化，请刷新 · "+p.PathName);
            }
        }
    }

    Bundle Capture(string root,bool directory,bool cross,bool remove,CancellationToken token)
    {
        var set=new Bundle();
        var todo=new Queue<(string path,bool folder)>();
        todo.Enqueue((root,directory));
        try
        {
            while(todo.TryDequeue(out var next))
            {
                token.ThrowIfCancellationRequested();
                var (path,dir)=next;
                var attrs=File.GetAttributes(path);
                if(attrs.HasFlag(FileAttributes.Directory)!=dir)throw new IOException("项目类型有变化");
                var issue=Reserved(path)??Protection.FileBlock(path,attrs)??Guard.Unsafe(path)??(cross?TreePolicy.Reject(attrs):null);
                if(issue!=null)throw new IOException($"{issue} · {path}");
                if(cross)Native.SingleStream(path);
                var h=Native.Open(path,remove,dir);
                try
                {
                    var info=dir?Native.FolderInfo(h):Native.Identify(h);
                    var node=new Part(path,path==root?"":Path.GetRelativePath(root,path),dir,info.Id,info.Stamp,
                        dir?0:new FileInfo(path).Length,File.GetLastWriteTimeUtc(path),h);
                    set.Items.Add(node);
                }
                catch{h.Dispose();throw;}
                if(dir)
                    foreach(var child in Directory.EnumerateFileSystemEntries(path).Order(StringComparer.Ordinal))
                        todo.Enqueue((child,File.GetAttributes(child).HasFlag(FileAttributes.Directory)));
            }
            return set;
        }
        catch{set.Dispose();throw;}
    }

    // Keep source handles exclusive while hashing, publishing and checking the final tree.
    Entry MoveTree(Entry e,string? stamp,CancellationToken token,IProgress<string>? progress)
    {
        bool published=false,staged=false;
        string tmp=Path.Combine(Path.GetDirectoryName(e.Target)!, ".guiyu-"+e.Id.ToString("N")+".partial-copy");
        try
        {
            if(Guard.Under(e.Target,e.Source)||Guard.Under(e.Source,e.Target))throw new IOException("来源与目标不能相互包含");
            if(e.FolderMove&&(Guard.Under(profile.Home,e.Source)||Guard.Under(AppContext.BaseDirectory,e.Source)))throw new IOException("含应用或历史目录，禁止移动");
            progress?.Report("正在检查全部子项 · "+e.Name);
            using var src=Capture(e.Source,e.FolderMove,e.VerifiedCopy,true,token);
            var first=src.Items[0];
            if(first.Id!=e.Identity||stamp!=null&&stamp!=first.Stamp)throw new IOException("来源或版本有变化，请刷新");
            var signature=src.Signature();
            if(e.TreeDigest!=null&&e.TreeDigest!=signature)throw new IOException("目录成员已变化，保留现状。请核对新增或替换的项目。");
            src.Unchanged();
            token.ThrowIfCancellationRequested();
            if(!e.VerifiedCopy)
            {
                e=e with{TreeDigest=signature};
                profile.Log.Save(e);
                foreach(var item in src.Items.Skip(1).Reverse())item.Handle.Dispose();
                Native.Rename(first.Handle,e.Target);
                return e with{State="Done",Message="已完整移动目录，保留子项与原文件身份"};
            }
            long total=src.Items.Sum(n=>n.Size);
            if(!TreePolicy.Enough(new DriveInfo(e.Target[..3]).AvailableFreeSpace,total,src.Items.Count))
                throw new IOException("目标盘可用空间不足，未复制");
            e=e with{BeforeId=e.Identity,Staging=tmp,Message="正在创建可核对副本 · "+tmp};
            profile.Log.Save(e);
            var pins=new Stack<SafeFileHandle>();
            var stagedIds=new List<string>();
            long written=0;
            try
            {
                foreach(var p in src.Items)
                {
                    token.ThrowIfCancellationRequested();
                    var dest=p.Relative.Length==0?tmp:Path.Combine(tmp,p.Relative);
                    if(p.Folder)
                    {
                        if(!CreateDirectoryW(dest,0))throw new Win32Exception(Marshal.GetLastWin32Error());
                        staged=true;
                        var h=Native.Open(dest,directory:true);
                        pins.Push(h);stagedIds.Add(Native.FolderInfo(h).Id);
                    }
                    else
                    {
                        using(var input=p.Reader())
                        using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                        {
                            staged=true;
                            p.Hash=CopyProof.Write(input,output,token);
                            if(output.Length!=p.Size||CopyProof.Digest(output,token)!=p.Hash)throw new IOException("副本校验失败，未移除原件");
                            stagedIds.Add(Native.Identify(output.SafeFileHandle).Id);
                        }
                        File.SetLastWriteTimeUtc(dest,p.Time);
                        written+=p.Size;
                    }
                    if(stagedIds.Count%32==1||stagedIds.Count==src.Items.Count)
                        progress?.Report($"跨盘复制 · {stagedIds.Count} / {src.Items.Count} 项  ·  {written/1048576.0:0.0} / {total/1048576.0:0.0} MB");
                }
                foreach(var p in src.Items.Where(x=>x.Folder).Reverse())
                    Directory.SetLastWriteTimeUtc(p.Relative==""?tmp:Path.Combine(tmp,p.Relative),p.Time);
            }
            finally{while(pins.TryPop(out var h))h.Dispose();}
            token.ThrowIfCancellationRequested();
            using(var stage=Native.Open(tmp,true,e.FolderMove))
            {
                if((e.FolderMove?Native.FolderInfo(stage):Native.Identify(stage)).Id!=stagedIds[0])throw new IOException("临时副本被替换");
                Native.Rename(stage,e.Target);
                published=true;
            }
            progress?.Report($"核对最终位置 · {e.Name} · SHA-256");
            using var dst=Capture(e.Target,e.FolderMove,true,false,token);
            if(dst.Items.Count!=src.Items.Count)throw new IOException("目标项目数量有变化");
            for(int i=0;i<src.Items.Count;i++)
            {
                var a=src.Items[i];var b=dst.Items[i];
                if(b.Id!=stagedIds[i]||a.Relative!=b.Relative||a.Folder!=b.Folder||a.Size!=b.Size)
                    throw new IOException("副本清单或文件身份有变化");
                if(a.Folder)continue;
                using var check=b.Reader();
                if(CopyProof.Digest(check,token)!=a.Hash)throw new IOException("最终文件校验失败");
            }
            src.Unchanged();dst.Unchanged();
            token.ThrowIfCancellationRequested();
            e=e with{Identity=dst.Items[0].Id,TreeDigest=e.FolderMove?dst.Signature():null,Staging=null,
                Message="目标内容已验证，源端清理待核对"};
            profile.Log.Save(e);
            // Commit boundary: no cancellation here. Each directory must be empty.
            foreach(var p in src.Items.AsEnumerable().Reverse())
            {
                Native.Retire(p.Handle);
                p.Handle.Dispose();
            }
            if(File.Exists(e.Source)||Directory.Exists(e.Source))throw new IOException("来源仍存在，请核对");
            return e with{State="Done",Message=$"跨盘完成 · {src.Items.Count} 项 · {total:N0} 字节 · SHA-256 一致"};
        }
        catch(Exception ex)
        {
            var why=ex is OperationCanceledException?"已取消":Guard.Describe(ex);
            if(!staged&&!published)return e with{State="Failed",Message=why};
            return e with{State="Review",Message=why+"，请核对来源与"+(published?e.Target:tmp)+"。未自动重试。"};
        }
    }
}