using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
namespace Harbor;
public static class ExtraChecks
{
    public static void Run(string sandbox)
    {
        string root = Path.Combine(sandbox, "Root"), sub = Path.Combine(root, "sub"), deep = Path.Combine(sub, "deep");
        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(root, "01-Alpha.TXT"), "same-content");
        File.WriteAllText(Path.Combine(root, "02-Gamma.txt"), "same-content");
        File.WriteAllText(Path.Combine(sub, "03-Beta.Txt"), "beta-content");
        File.WriteAllText(Path.Combine(sub, "03-Same.dat"), "AAAA");
        File.WriteAllText(Path.Combine(deep, "03-Same.dat"), "BBBB");
        File.WriteAllText(Path.Combine(root, "05-EmptyA.bin"), "");
        File.WriteAllText(Path.Combine(deep, "05-EmptyB.bin"), "");
        File.WriteAllText(Path.Combine(deep, "06-Deep.MD"), "deep-content");
        ParseChecks();
        Listing listing = Catalog.Scan(new[] { root }, CancellationToken.None);
        True(listing.Errors.Count == 0, "扫描不应产生错误");
        HashSet<string> paths = Paths(listing.Files);
        True(paths.Count == 8, "嵌套目录应扫描到 8 个文件");
        True(paths.All(f => File.Exists(f)), "扫描结果应全部存在");
        Listing overlap = Catalog.Scan(new[] { root, sub, root, deep }, CancellationToken.None);
        True(overlap.Files.Count == 8, "重叠根不应重复列出文件");
        True(Paths(overlap.Files).SetEquals(paths), "重叠根结果应一致");
        True(overlap.Errors.Count == 0, "重叠根扫描不应产生错误");
        FilterChecks(listing);
        DuplicateChecks(listing);
        ExpectCancel(t => Catalog.Scan(new[] { root }, t));
        ExpectCancel(t => Catalog.FindCopies(listing, t));
    }
    static void ParseChecks()
    {
        True(Naming.Parse("07-Report.txt").Code == "07", "应解析出两位代码");
        foreach (string bad in new[] { "０７-Report", "07－Report", "12-31", "2024-01-01", "07-02-B", "07-" })
        {
            var (code, reason) = Naming.Parse(bad);
            True(code is null && !string.IsNullOrWhiteSpace(reason), $"应拒绝并给出原因：{bad}");
        }
    }
    static void FilterChecks(Listing listing)
    {
        var beta = Catalog.Filter(listing.Files, "beta", ".TXT", "SUB").Select(f => f.FullPath).ToList();
        True(beta.Count == 1 && beta[0].EndsWith("03-Beta.Txt", StringComparison.OrdinalIgnoreCase), "名称、扩展名、路径组合筛选");
        var deepSame = Catalog.Filter(listing.Files, "same", "DAT", "deep").Select(f => f.FullPath).ToList();
        True(deepSame.Count == 1 && deepSame[0].Contains("deep", StringComparison.OrdinalIgnoreCase), "无点扩展名与路径筛选");
        var md = Catalog.Filter(listing.Files, "", ".md", "DEEP").Select(f => f.FullPath).ToList();
        True(md.Count == 1 && md[0].EndsWith("06-Deep.MD", StringComparison.OrdinalIgnoreCase), "空名称与扩展名筛选");
        var alpha = Catalog.Filter(listing.Files, "alpha", ".txt", "").Select(f => f.FullPath).ToList();
        True(alpha.Count == 1, "空路径筛选");
        True(Catalog.Filter(listing.Files, "", "", "").Count() == 8, "空条件应返回全部");
    }
    static void DuplicateChecks(Listing listing)
    {
        var names = Catalog.FindCopies(listing, CancellationToken.None)
            .Select(d => Path.GetFileName(d.File.FullPath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        True(names.Contains("01-Alpha.TXT") && names.Contains("02-Gamma.txt"), "异名同内容应识别副本");
        True(names.Contains("05-EmptyA.bin") && names.Contains("05-EmptyB.bin"), "空文件应识别副本");
        True(!names.Contains("03-Same.dat"), "同名同大小异内容不应识别副本");
        True(!names.Contains("03-Beta.Txt") && !names.Contains("06-Deep.MD"), "唯一内容不应识别副本");
    }
    static void ExpectCancel(Func<CancellationToken, object?> action)
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        try { action(cts.Token); throw new Exception("取消未生效"); }
        catch (OperationCanceledException) { }
    }
    static HashSet<string> Paths(IEnumerable<Item> files) =>
        files.Select(f => Path.GetFullPath(f.FullPath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    static void True(bool condition, string message) { if (!condition) throw new Exception(message); }
}

