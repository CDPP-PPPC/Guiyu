using System.Security.Cryptography;

namespace Harbor;

public static class Catalog
{
    public static Listing Scan(IEnumerable<string> roots,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Listing output=new([],[]);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack=new Stack<string>(roots);
        while(stack.TryPop(out var current))
        {
            token.ThrowIfCancellationRequested();
            if(!seen.Add(Path.TrimEndingDirectorySeparator(current)))continue;
            try
            {
                if(Guard.Unsafe(current) is string issue)
                {
                    output.Errors.Add(current+" · "+issue);
                    continue;
                }
                if(Directory.Exists(current))
                {
                    using var pinned=Native.Open(current,directory:true);
                    foreach(var entry in Directory.EnumerateFileSystemEntries(current))
                    {
                        token.ThrowIfCancellationRequested();
                        stack.Push(entry);
                    }
                }
                else
                {
                    var info=new FileInfo(current);
                    output.Files.Add(new(current,info.Length,info.LastWriteTime));
                }
            }
            catch(Exception e) when(e is not OperationCanceledException)
            {output.Errors.Add(current+" · "+Guard.Describe(e));}
        }
        return output;
    }
    public static IEnumerable<Item> Filter(IEnumerable<Item> files,string name,string type,string path)
        =>Filters.Filter(files,name.Trim(),type.Trim(),path.Trim());

    public static List<Duplicate> FindCopies(Listing listing,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result=new List<Duplicate>();
        byte[] block=new byte[128*1024];
        int number=0;
        foreach(var group in listing.Files.DistinctBy(x=>x.FullPath,StringComparer.OrdinalIgnoreCase)
            .GroupBy(x=>x.Size).Where(g=>g.Count()>1))
        {
            var hashes=new Dictionary<string,List<Item>>();
            foreach(var item in group)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if(Guard.Unsafe(item.FullPath) is string issue)throw new IOException(issue);
                    using var file=new FileStream(item.FullPath,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
                    if(file.Length!=item.Size || File.GetLastWriteTime(item.FullPath)!=item.Modified)
                        throw new IOException("文件已改变，请刷新");
                    using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    int n;
                    while((n=file.Read(block))>0)
                    {
                        token.ThrowIfCancellationRequested();
                        hash.AppendData(block,0,n);
                    }
                    var digest=Convert.ToHexString(hash.GetHashAndReset());
                    if(!hashes.TryGetValue(digest,out var list))hashes[digest]=list=[];
                    list.Add(item);
                }
                catch(Exception e) when(e is not OperationCanceledException)
                {listing.Errors.Add(item.FullPath+" · "+Guard.Describe(e));}
            }
            foreach(var same in hashes.Values.Where(v=>v.Count>1))
            {
                var label=$"第 {++number} 组";
                result.AddRange(same.Select(x=>new Duplicate(label,x)));
            }
        }
        return result;
    }
}