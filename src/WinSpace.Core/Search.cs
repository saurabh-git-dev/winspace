using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinSpace.Core;

public enum SearchKind
{
    App,
    Project,
    Folder,
    File,
}

/// <summary>Where a result came from. Fast sources answer instantly from memory; Index is the slow one.</summary>
public enum SearchSource
{
    Saved,
    Apps,
    Recent,
    Index,
    /// <summary>WinSpace's own index (drives Windows' index skips).</summary>
    Local,
}

/// <summary>One thing search can open. <see cref="Key"/> identifies it across sources and in the pick history.</summary>
public sealed record SearchItem(SearchKind Kind, string Name, string Path, SearchSource Source)
{
    /// <summary>For apps from the Start menu: what to launch (a shortcut path or "shell:AppsFolder\…").</summary>
    public string? Target { get; init; }

    /// <summary>A folder that is a git repository, so it can be opened as code.</summary>
    public bool IsRepo { get; init; }

    public string Key => (Kind == SearchKind.App ? "app:" : "") + Path.TrimEnd('\\').ToLowerInvariant();
}

/// <summary>
/// What you picked, and after typing what. Kept in a small local file; older picks count for less
/// (half every two weeks), so the ranking follows what you use now.
/// </summary>
public sealed class SearchHistory
{
    public const double HalfLifeDays = 14;
    public const int MaxEntries = 600;

    public sealed class Entry
    {
        /// <summary>Pick count, decayed to <see cref="LastUtc"/>.</summary>
        public double Weight { get; set; }
        public DateTime LastUtc { get; set; }
        /// <summary>Typed text (lower case) → times this was picked after typing it.</summary>
        public Dictionary<string, int> Queries { get; set; } = new();
    }

    public Dictionary<string, Entry> Entries { get; set; } = new();

    public void Record(string key, string? query, DateTime nowUtc)
    {
        if (!Entries.TryGetValue(key, out var e)) Entries[key] = e = new Entry();
        e.Weight = Decay(e.Weight, e.LastUtc, nowUtc) + 1;
        e.LastUtc = nowUtc;
        var q = Normalize(query);
        if (q.Length > 0) e.Queries[q] = e.Queries.TryGetValue(q, out var n) ? n + 1 : 1;
        if (e.Queries.Count > 20)
            foreach (var drop in e.Queries.OrderBy(kv => kv.Value).Take(e.Queries.Count - 20).Select(kv => kv.Key).ToList())
                e.Queries.Remove(drop);
        if (Entries.Count > MaxEntries) Prune(nowUtc);
    }

    /// <summary>How much you use it now: decayed pick count (0 if never picked).</summary>
    public double Frecency(string key, DateTime nowUtc) =>
        Entries.TryGetValue(key, out var e) ? Decay(e.Weight, e.LastUtc, nowUtc) : 0;

    /// <summary>Times you picked it after typing this, or something this starts or is started by ("ac" ↔ "acm").</summary>
    public int QueryHits(string key, string? query)
    {
        var q = Normalize(query);
        if (q.Length == 0 || !Entries.TryGetValue(key, out var e)) return 0;
        var hits = 0;
        foreach (var (typed, n) in e.Queries)
            if (typed.StartsWith(q, StringComparison.Ordinal) || q.StartsWith(typed, StringComparison.Ordinal)) hits += n;
        return hits;
    }

    public void Clear() => Entries.Clear();

    private void Prune(DateTime nowUtc)
    {
        foreach (var key in Entries.OrderBy(kv => Decay(kv.Value.Weight, kv.Value.LastUtc, nowUtc)).Take(Entries.Count - MaxEntries).Select(kv => kv.Key).ToList())
            Entries.Remove(key);
    }

    private static double Decay(double weight, DateTime lastUtc, DateTime nowUtc)
    {
        if (weight <= 0) return 0;
        var days = Math.Max(0, (nowUtc - lastUtc).TotalDays);
        return weight * Math.Pow(0.5, days / HalfLifeDays);
    }

    private static string Normalize(string? query) => string.Join(' ', (query ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static SearchHistory Load(string file)
    {
        try
        {
            if (File.Exists(file)) return JsonSerializer.Deserialize<SearchHistory>(File.ReadAllText(file), Json) ?? new();
        }
        catch (Exception)
        {
            // A damaged history isn't worth an error: start fresh.
        }
        return new SearchHistory();
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, file, overwrite: true);
    }
}

/// <summary>A ranked result: higher <see cref="Score"/> is better.</summary>
public sealed record RankedItem(SearchItem Item, double Score);

/// <summary>
/// Orders results: how well it matches what you typed, then what you picked after typing this before,
/// then how often and recently you open it, then your type order (apps, projects, folders, files).
/// Saved items sit above look-alike files from the index.
/// </summary>
public static class SearchRanker
{
    public static IReadOnlyList<RankedItem> Rank(IEnumerable<SearchItem> items, string? query, SearchHistory history, DateTime nowUtc)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var best = new Dictionary<string, RankedItem>();
        var wild = Wildcard.Matcher(query);
        foreach (var item in items)
        {
            var score = ScoreOf(item, words, query, history, nowUtc, wild);
            if (score is null) continue;
            // The same thing from two sources (a saved folder that is also a recent one): keep the better.
            if (!best.TryGetValue(item.Key, out var had) || had.Score < score || (had.Score == score && Better(item.Source, had.Item.Source)))
                best[item.Key] = new RankedItem(item, score.Value);
        }
        return best.Values
            .OrderByDescending(r => r.Score)
            .ThenBy(r => KindOrder(r.Item.Kind))
            .ThenBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static double? ScoreOf(SearchItem item, string[] words, string? query, SearchHistory history, DateTime nowUtc,
        Func<string, bool>? wild = null)
    {
        double match = 0;
        if (wild is not null)
        {
            // "*.pdf", "report*2024": the name must fit the pattern.
            if (!wild(item.Name)) return null;
            match = 95;
        }
        else if (words.Length > 0)
        {
            int m;
            if (item.Source == SearchSource.Saved)
            {
                // Your own few items: loose letters in the name are fine ("wnsp"), the path only as real text.
                m = QuickMenu.Score(item.Name, item.Kind == SearchKind.App ? "" : item.Path, words);
                if (m < 0 || m > LooseLimit * words.Length) return null;
            }
            else
            {
                // Hundreds of apps and files: the name must contain what you typed (at a word start, or inside it),
                // or nearly (a typo, a sound-alike), else "rep" would find "fiREfox Private". Paths are ignored: they're full of unrelated words.
                m = QuickMenu.Score(item.Name, "", words);
                if (m < 0 || m > SubstringLimit * words.Length) return null;
            }
            match = 100 - Math.Min(m, 90);
        }
        var used = history.Frecency(item.Key, nowUtc);
        var hits = Math.Min(history.QueryHits(item.Key, query), 5);
        return match
            + 30 * hits                       // picked after typing this before: strongest learning
            + 18 * Math.Log2(1 + used)        // often and lately
            + (item.Source == SearchSource.Saved ? 12 : item.Source == SearchSource.Recent ? 6 : 0)
            + (3 - KindOrder(item.Kind)) * 2  // ties: apps, projects, folders, files
            - DepthPenalty(item);
    }

    /// <summary>Files buried deep in folders are rarely the one you want: a small step down per level past four.</summary>
    public static double DepthPenalty(SearchItem item)
    {
        if (item.Source is not (SearchSource.Index or SearchSource.Local)) return 0;
        var depth = item.Path.Count(c => c == '\\');
        return Math.Min(Math.Max(0, depth - 4), 10);
    }

    /// <summary>Per typed word: up to 5 is "the text contains it", 6 a typo, 7 a sound-alike; 8+ is letters scattered through it; 40+ is in the path.</summary>
    private const int SubstringLimit = 7, LooseLimit = 45;

    public static int KindOrder(SearchKind kind) => kind switch
    {
        SearchKind.App => 0,
        SearchKind.Project => 1,
        SearchKind.Folder => 2,
        _ => 3,
    };

    private static bool Better(SearchSource a, SearchSource b) => (int)a < (int)b;
}

/// <summary>How the menu shows ranked results: a best match on top, then each kind in your order, a few of each.</summary>
public static class SearchLayout
{
    public const string BestMatch = "Best match";

    public static string SectionOf(SearchKind kind) => kind switch
    {
        SearchKind.App => "Apps",
        SearchKind.Project => "Projects",
        SearchKind.Folder => "Folders",
        _ => "Files",
    };

    /// <summary>A pattern ("*.mp4") lists what fits, up to this many of each kind; the menu scrolls.</summary>
    public const int ListingLimit = 500;

    public static int LimitOf(SearchKind kind, bool listing = false) => listing ? ListingLimit : kind == SearchKind.File ? 10 : 6;

    /// <summary>"10 of 85" when more were found than shown, else just the number.</summary>
    public static string CountText(int shown, int found, bool more = false) =>
        found > shown || more ? $"{shown} of {found}{(more ? "+" : "")}" : $"{shown}";

    public static IReadOnlyList<(RankedItem Result, string Section)> Arrange(IReadOnlyList<RankedItem> ranked, bool listing = false)
    {
        var rows = new List<(RankedItem, string)>();
        if (ranked.Count == 0) return rows;
        var top = ranked[0];
        rows.Add((top, BestMatch));
        foreach (var kind in new[] { SearchKind.App, SearchKind.Project, SearchKind.Folder, SearchKind.File })
        {
            foreach (var r in ranked.Where(r => r.Item.Kind == kind && !ReferenceEquals(r, top)).Take(LimitOf(kind, listing)))
                rows.Add((r, SectionOf(kind)));
        }
        return rows;
    }
}

/// <summary>
/// One search as you type: fast sources answer right away, the slow one adds its results when ready.
/// Every new query starts a new generation, and late results from an older one are dropped.
/// </summary>
public sealed class SearchSession
{
    private readonly Dictionary<SearchSource, IReadOnlyList<SearchItem>> _batches = new();

    public int Generation { get; private set; }
    public string Query { get; private set; } = "";

    /// <summary>Sources still running for this query (e.g. the index).</summary>
    public HashSet<SearchSource> Pending { get; } = new();

    public int Start(string query, IEnumerable<SearchSource> slowSources)
    {
        Generation++;
        Query = query;
        _batches.Clear();
        Pending.Clear();
        foreach (var s in slowSources) Pending.Add(s);
        return Generation;
    }

    /// <summary>Adds a source's results. False (and ignored) when they belong to an older query.</summary>
    public bool Add(int generation, SearchSource source, IReadOnlyList<SearchItem> items)
    {
        if (generation != Generation) return false;
        _batches[source] = items;
        Pending.Remove(source);
        return true;
    }

    public IEnumerable<SearchItem> All => _batches.Values.SelectMany(b => b);
}
