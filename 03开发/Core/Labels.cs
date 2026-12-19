using System;
using System.IO;

namespace Harbor;

public static class Labels
{
    public static (string Kind, string Hex) Describe(string fileName, bool directory)
    {
        if (directory) return ("文件夹", "#D97706");
        var ext = (Path.GetExtension(fileName) ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".doc" or ".docx" or ".txt" or ".rtf" or ".md" or ".odt" => ("文档", "#2563EB"),
            ".xls" or ".xlsx" or ".csv" or ".ods" => ("表格", "#16A34A"),
            ".ppt" or ".pptx" or ".odp" or ".key" => ("演示", "#EA580C"),
            ".pdf" => ("PDF", "#DC2626"),
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".svg" or ".ico" or ".tif" or ".tiff" or ".heic" or ".avif" => ("图片", "#9333EA"),
            ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".m4a" or ".wma" => ("音频", "#DB2777"),
            ".mp4" or ".mkv" or ".mov" or ".avi" or ".wmv" or ".webm" or ".flv" or ".m4v" => ("视频", "#7C3AED"),
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" or ".xz" or ".tgz" => ("压缩包", "#B45309"),
            ".cs" or ".js" or ".ts" or ".tsx" or ".jsx" or ".py" or ".java" or ".c" or ".cpp" or ".h" or ".hpp" or ".go" or ".rs" or ".rb" or ".php" or ".swift" or ".kt" or ".html" or ".css" or ".scss" or ".json" or ".xml" or ".yaml" or ".yml" or ".sql" or ".sh" or ".ps1" or ".vue" => ("代码", "#0891B2"),
            ".exe" or ".dll" or ".msi" or ".com" or ".bat" or ".cmd" or ".apk" or ".appx" or ".msix" or ".scr" => ("可执行", "#475569"),
            _ => ("其他", "#6B7280")
        };
    }
}
