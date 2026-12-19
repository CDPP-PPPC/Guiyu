using System;
using System.Collections.Generic;
using System.Linq;

namespace Harbor;

public static class PreviewScope
{
    public static List<Plan> Visible(IEnumerable<Plan> all, string status, string query)
    {
        var wanted = status ?? string.Empty;
        var keyword = (query ?? string.Empty).Trim();
        return (all ?? Enumerable.Empty<Plan>())
            .Where(p => p is not null
                && (wanted.Length == 0 || string.Equals(p.Status, wanted, StringComparison.OrdinalIgnoreCase))
                && (keyword.Length == 0 || (p.Name ?? string.Empty).Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    public static Plan[] ToMove(IEnumerable<Plan> visible, IEnumerable<Plan> selection)
    {
        var source = (visible ?? Enumerable.Empty<Plan>()).Where(p => p is not null);
        var selected = (selection ?? Enumerable.Empty<Plan>()).Where(p => p is not null).ToHashSet();
        var restrict = selected.Count > 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return source
            .Where(p => string.Equals(p.Status, "Ready", StringComparison.OrdinalIgnoreCase)
                && (!restrict || selected.Contains(p))
                && seen.Add(p.Source ?? string.Empty))
            .ToArray();
    }
}
