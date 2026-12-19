#nullable enable
using System;
using System.IO;

namespace Harbor;

internal static class TreePolicy
{
    public static string? Reject(FileAttributes a)
    {
        if ((a & FileAttributes.ReparsePoint) != 0) return "重解析点";
        if ((a & (FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000)) != 0) return "离线或召回占位";
        if ((a & FileAttributes.SparseFile) != 0) return "稀疏文件";
        if ((a & FileAttributes.Compressed) != 0) return "压缩文件";
        if ((a & FileAttributes.Encrypted) != 0) return "加密文件";
        if ((a & FileAttributes.Temporary) != 0) return "临时文件";
        if ((a & (FileAttributes.System | FileAttributes.Hidden | FileAttributes.Device)) != 0) return "系统、隐藏或设备文件";
        if ((a & (FileAttributes.ReadOnly | FileAttributes.Directory)) == FileAttributes.ReadOnly) return "只读文件";
        return null;
    }

    public static bool Enough(long available, long bytes, int nodes) =>
        available >= 0 && bytes >= 0 && nodes >= 0 &&
        available >= bytes + (decimal)nodes * 4096 + 16 * 1024 * 1024;
}
