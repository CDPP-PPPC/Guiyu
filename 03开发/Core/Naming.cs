#nullable enable
using System;

namespace Harbor;

public static class Naming
{
    private static readonly string[] TempExts = [".lnk", ".url", ".tmp", ".temp", ".part", ".crdownload", ".download", ".partial", ".opdownload", ".aria2", ".!qb", ".!ut", ".filepart", ".partialdownload", ".website"];

    public static bool Temporary(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string t = name.Trim();
        if (t.StartsWith("~", StringComparison.Ordinal) || t.EndsWith("~", StringComparison.Ordinal)) return true;
        foreach (string e in TempExts)
            if (t.EndsWith(e, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static (string? Code, string Reason) Parse(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return (null, "文件名为空");
        if (name.Contains('/') || name.Contains('\\')) return (null, "仅支持文件名，不能包含路径");
        if (Temporary(name)) return (null, "临时或下载中文件不参与编号");
        foreach (char c in name.Take(3))
            if (c is >= '\uFF10' and <= '\uFF19' or '\uFF0D' or '\uFF0E')
                return (null, "编号和短横线请用半角字符");
        string stem = name;
        int dot = name.LastIndexOf('.');
        if (dot == 0) return (null, "缺少编号");
        if (dot > 0) stem = name[..dot];
        if (stem.Length < 3) return (null, "格式应为“两位数字-主体”");
        if (!char.IsAsciiDigit(stem[0]) || !char.IsAsciiDigit(stem[1]) || stem[2] != '-')
            return (null, "缺少编号或短横线，例如 01-笔记");
        string body = stem[3..].Trim();
        if (body.Length == 0) return (null, "短横线后主体不能为空");
        int i = 0;
        while (i < body.Length && char.IsAsciiDigit(body[i])) i++;
        if (i > 0 && (i == body.Length || body[i] is '-' or '/' or '.' or '月' or '日' or '号'))
            return (null, "疑似日期、月份或多级前缀");
        return (stem[..2], $"编号有效，主体为“{body}”");
    }
}


