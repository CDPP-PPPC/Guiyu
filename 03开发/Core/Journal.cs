#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Harbor;

public sealed class Journal(string directory)
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly EnumerationOptions JsonEnumerationOptions = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        MatchCasing = MatchCasing.CaseInsensitive,
        MatchType = MatchType.Simple,
        ReturnSpecialDirectories = false
    };

    private readonly string _directory = Path.GetFullPath(directory);
    private readonly object _gate = new();

    public void Save(Entry e)
    {
        ArgumentNullException.ThrowIfNull(e);

        lock (_gate)
        {
            Directory.CreateDirectory(_directory);

            string targetPath = Path.Combine(_directory, $"{e.Id:N}.json");
            string tempPath = Path.Combine(_directory, $".{e.Id:N}.{Guid.NewGuid():N}.tmp");

            try
            {
                using (FileStream stream = new(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    4096,
                    FileOptions.WriteThrough))
                {
                    JsonSerializer.Serialize(stream, e, SerializerOptions);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(tempPath, targetPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
        }
    }

    public List<Entry> Read()
    {
        lock (_gate)
        {
            if (!Directory.Exists(_directory))
            {
                return new List<Entry>();
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(_directory, "*.json", JsonEnumerationOptions)
                    .Where(static path => string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
            }
            catch (IOException ex)
            {
                throw InvalidData(_directory, "无法枚举日志目录中的 .json 文件。", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw InvalidData(_directory, "无权读取日志目录。", ex);
            }

            List<Entry> entries = new(files.Length);
            foreach (string file in files)
            {
                entries.Add(ReadEntry(file));
            }

            return entries
                .OrderByDescending(static entry => entry.Time)
                .ThenBy(static entry => entry.Id)
                .ToList();
        }
    }

    private static Entry ReadEntry(string path)
    {
        string fileName = Path.GetFileName(path);
        string extension = Path.GetExtension(fileName);
        if (!string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase))
        {
            throw InvalidData(path, "文件名必须使用 .json 扩展名。");
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        if (!Guid.TryParseExact(stem, "N", out Guid fileId))
        {
            throw InvalidData(path, "文件名不是有效的 Id N 格式。");
        }

        Entry? entry;
        try
        {
            using FileStream stream = new(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                4096,
                FileOptions.SequentialScan);

            entry = JsonSerializer.Deserialize<Entry>(stream, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw InvalidData(path, "JSON 内容损坏或格式不正确。", ex);
        }
        catch (NotSupportedException ex)
        {
            throw InvalidData(path, "JSON 内容包含不支持的类型。", ex);
        }
        catch (IOException ex)
        {
            throw InvalidData(path, "读取日志文件失败。", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw InvalidData(path, "无权读取日志文件。", ex);
        }

        if (entry is null)
        {
            throw InvalidData(path, "JSON 内容为 null。");
        }

        if (entry.Id != fileId)
        {
            throw InvalidData(path, "文件名与 Id 不一致。");
        }

        ValidateEntry(entry, path);
        return entry;
    }

    private static void ValidateEntry(Entry entry, string path)
    {
        if (entry.Id == Guid.Empty)
        {
            throw InvalidData(path, "Id 不能为空。");
        }

        if (entry.Batch == Guid.Empty)
        {
            throw InvalidData(path, "Batch 不能为空。");
        }

        if (string.IsNullOrWhiteSpace(entry.Kind))
        {
            throw InvalidData(path, "Kind 不能为空。");
        }

        if (string.IsNullOrWhiteSpace(entry.Source))
        {
            throw InvalidData(path, "Source 不能为空。");
        }

        if (string.IsNullOrWhiteSpace(entry.Target))
        {
            throw InvalidData(path, "Target 不能为空。");
        }

        if (string.IsNullOrWhiteSpace(entry.Identity))
        {
            throw InvalidData(path, "Identity 不能为空。");
        }

        if (entry.Message is null)
        {
            throw InvalidData(path, "Message 不能为 null。");
        }

        if (entry.State is not ("Pending" or "Done" or "Failed" or "Review"))
        {
            throw InvalidData(path, "State 不是 Pending、Done、Failed 或 Review。");
        }

        if (entry.Time == default)
        {
            throw InvalidData(path, "Time 不能为空。");
        }
    }

    private static InvalidDataException InvalidData(string path, string message, Exception? innerException = null)
    {
        InvalidDataException exception = new($"日志文件无效：{path}：{message}", innerException);
        exception.Data["Path"] = path;
        return exception;
    }
}
