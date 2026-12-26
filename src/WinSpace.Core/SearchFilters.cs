namespace WinSpace.Core;

/// <summary>Helpers for the slow file search: building the index query and skipping noise.</summary>
public static class SearchFilters
{
    /// <summary>Folders full of files you never open by hand: package caches, build output, tool data.</summary>
    private static readonly string[] NoisyParts =
    {
        @"\node_modules\", @"\.git\", @"\go\pkg\mod\", @"\.nuget\", @"\appdata\", @"\bin\debug\", @"\bin\release\",
        @"\obj\", @"\.vs\", @"\.idea\", @"\__pycache__\", @"\.venv\", @"\venv\", @"\site-packages\", @"\.cache\",
        @"\$recycle.bin\", @"\windows\winsxs\", @"\.gradle\", @"\.m2\", @"\target\debug\", @"\target\release\",
        @"\_deps\", @"\third_party\", @"\vendor\", @"\cmakefiles\", @"\dist\", @"\.next\", @"\.terraform\",
    };

    public static bool IsNoise(string path)
    {
        var p = path.ToLowerInvariant() + @"\";
        foreach (var part in NoisyParts)
            if (p.Contains(part, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>
    /// A Windows Search SQL query for names with words starting with each typed word (fast: it uses the
    /// full-text index; "contains anywhere" takes seconds). Null when there's nothing worth asking.
    /// </summary>
    public static string? IndexQuery(string? query, int top, IEnumerable<string>? folders = null)
    {
        // Wildcards split words: "report*2024" asks the index for names with "report…" and "2024…" (then filtered exactly).
        var words = (query ?? "")
            .Split(new[] { ' ', '*', '?' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Clean)
            .Where(w => w.Length > 0)
            .ToList();
        if (words.Count == 0 || words.Sum(w => w.Length) < 2) return null;
        var contains = string.Join(" AND ", words.Select(w => $"\"{w}*\""));
        return $"SELECT TOP {top} System.ItemPathDisplay, System.ItemNameDisplay, System.ItemType FROM SystemIndex " +
               $"WHERE {Scope(folders)} AND CONTAINS(System.FileName, '{contains}') ORDER BY System.DateModified DESC";
    }

    /// <summary>
    /// Where to look. The whole index is mostly package caches and tool data (they bury real files and
    /// can't be excluded quickly), so search only the folders given: yours, plus saved ones. None: everywhere.
    /// </summary>
    public static string Scope(IEnumerable<string>? folders)
    {
        var list = (folders ?? Enumerable.Empty<string>())
            .Where(f => !string.IsNullOrWhiteSpace(f) && !f.Contains('\''))
            .Select(f => f.TrimEnd('\\'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        // Drop folders inside another listed folder: the outer one already covers them.
        list = list.Where(f => !list.Any(o => !ReferenceEquals(o, f) && f.StartsWith(o + "\\", StringComparison.OrdinalIgnoreCase))).ToList();
        if (list.Count == 0) return "SCOPE='file:'";
        return "(" + string.Join(" OR ", list.Select(f => $"SCOPE='file:{f}'")) + ")";
    }

    /// <summary>Keeps letters, digits and a few safe marks; drops anything that could break the query.</summary>
    private static string Clean(string word) =>
        new string(word.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').ToArray()).Trim('.', '-');
}
