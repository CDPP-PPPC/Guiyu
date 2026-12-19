#nullable enable
using System; using System.IO; using System.Linq;
namespace Harbor;
public static class TransferChecks
{
    public static void Run(string sandbox) {
        if (string.IsNullOrWhiteSpace(sandbox) || File.Exists(sandbox) || (Directory.Exists(sandbox) && Directory.EnumerateFileSystemEntries(sandbox).Any()))
            throw new InvalidOperationException("sandbox 必须是不存在或为空的新目录");
        var src = Path.Combine(sandbox, "src"); var dest = Path.Combine(sandbox, "dest");
        Put(Path.Combine(src, "资料", "子"), "a.txt", "payload");
        Put(Path.Combine(src, "空目录"));
        Put(Path.Combine(dest, "资料"), "keep.txt", "keep");
        Guid renameId = Guid.Empty, moveId = Guid.Empty;
        using (var p = new Profile(Path.Combine(sandbox,"记录")))
        {
            var e = new Engine(p);
            var cf = e.Organize(src, new[] { Item(e, src, "资料") }, dest);
            Ensure(cf.Count == 1 && !Done(cf[0]) && File.ReadAllText(Path.Combine(src, "资料", "子", "a.txt")) == "payload" && File.ReadAllText(Path.Combine(dest, "资料", "keep.txt")) == "keep", "同名冲突应失败且保留原状");
            var rn = e.Organize(src, new[] { Item(e, src, "资料") }, src, "改名后");
            Ensure(rn.Count == 1 && Done(rn[0]) && !Directory.Exists(Path.Combine(src, "资料")) && Directory.Exists(Path.Combine(src, "改名后", "子")), "同卷整目录改名失败"); renameId = rn[0].Id;
            var mv = e.Organize(src, new[] { Item(e, src, "改名后") }, dest);
            Ensure(mv.Count == 1 && Done(mv[0]) && !Directory.Exists(Path.Combine(src, "改名后")) && File.ReadAllText(Path.Combine(dest, "改名后", "子", "a.txt")) == "payload", "移动失败"); moveId = mv[0].Id;
        }
        using (var p = new Profile(Path.Combine(sandbox,"记录")))
        {
            var e = new Engine(p);
            var u1 = e.Undo(moveId);
            Ensure(u1.Count == 1 && Done(u1[0]) && Directory.Exists(Path.Combine(src, "改名后")) && !Directory.Exists(Path.Combine(dest, "改名后")), "重启后反序撤销移动失败");
            var u2 = e.Undo(renameId);
            Ensure(u2.Count == 1 && Done(u2[0]) && !Directory.Exists(Path.Combine(src, "改名后")) && File.ReadAllText(Path.Combine(src, "资料", "子", "a.txt")) == "payload", "重启后反序撤销改名失败");
            var ev = e.Organize(src, new[] { Item(e, src, "空目录") }, dest);
            Ensure(ev.Count == 1 && Done(ev[0]) && Directory.Exists(Path.Combine(dest, "空目录")) && !Directory.EnumerateFileSystemEntries(Path.Combine(dest, "空目录")).Any(), "空目录移动失败");
            Ensure(Done(e.Undo(ev[0].Id).Single()) && Directory.Exists(Path.Combine(src, "空目录")) && !Directory.Exists(Path.Combine(dest, "空目录")), "空目录撤销失败");
        }
    }
    private static DeskItem Item(Engine e, string folder, string name) => e.Browse(folder).Single(i => i.Name == name && i.IsFolder);
    private static bool Done(Entry x) => x.State.ToString() == "Done";
    private static void Ensure(bool ok, string msg) { if (!ok) throw new InvalidOperationException(msg); }
    private static void Put(string folder, string? file = null, string? text = null) { Directory.CreateDirectory(folder); if (file is not null) File.WriteAllText(Path.Combine(folder, file), text ?? ""); }
}
