using System;
using System.Collections.Generic;

namespace Harbor;

public static class NameCheck
{
    public static string? Error(string name)
    {
        if (string.IsNullOrEmpty(name)) return "名称不能为空。";
        if (name.Length > 255) return "名称超过 255 个 UTF-16 代码单元。";
        if (name is "." or "..") return "名称不能表示相对路径。";
        if (name.IndexOfAny(new[] { '\\', '/' }) >= 0) return "名称不能包含路径分隔符。";
        if (name.Contains(':')) return "名称不能包含冒号或备用数据流。";
        if (name.IndexOfAny(new[] { '<', '>', '"', '|', '?', '*' }) >= 0) return "名称包含 Windows 禁止的字符。";
        if (name[^1] is ' ' or '.') return "名称不能以空格或点结尾。";
        foreach (char c in name) if (char.IsControl(c)) return "名称不能包含控制字符。";
        int dot = name.IndexOf('.');
        var stem = dot < 0 ? name : name[..dot];
        if (Reserved.Contains(stem.TrimEnd())) return "名称不能使用 Windows 保留设备名。";
        return null;
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "COM¹","COM²","COM³","LPT¹","LPT²","LPT³","CONIN$", "CONOUT$" };
}
