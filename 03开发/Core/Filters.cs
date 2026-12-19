using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Harbor;

public static class Filters
{
    public static IEnumerable<Item> Filter(IEnumerable<Item> files, string name, string type, string path)
    {
        var hasType = !string.IsNullOrEmpty(type);
        var ext = hasType ? type.TrimStart('.') : string.Empty;
        return files.Where(f =>
        {
            var full = f.FullPath;
            return (string.IsNullOrEmpty(name) || Path.GetFileName(full).Contains(name, StringComparison.OrdinalIgnoreCase))
                && (!hasType || string.Equals(Path.GetExtension(full).TrimStart('.'), ext, StringComparison.OrdinalIgnoreCase))
                && (string.IsNullOrEmpty(path) || (Path.GetDirectoryName(full) ?? string.Empty).Contains(path, StringComparison.OrdinalIgnoreCase));
        });
    }
}
