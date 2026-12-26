using System.Reflection;

namespace WinSpace.Core;

public readonly record struct Candidate(string Word, int Distance, long Count);

/// <summary>
/// English words with how often each is used, plus a fast "words within N typos" search.
/// The search compares only words of similar length, with an edit distance that stops early,
/// which takes a few milliseconds per unknown word.
/// </summary>
public sealed class WordFrequency
{
    private readonly Dictionary<string, long> _counts = new(StringComparer.Ordinal);
    private readonly Dictionary<int, List<KeyValuePair<string, long>>> _byLength = new();

    public int Count => _counts.Count;

    /// <summary>Reads "word count" lines.</summary>
    public static WordFrequency Parse(IEnumerable<string> lines)
    {
        var f = new WordFrequency();
        foreach (var raw in lines)
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            var space = line.LastIndexOf(' ');
            if (space <= 0 || !long.TryParse(line.AsSpan(space + 1), out var count)) continue;
            f.Add(line[..space].Trim(), count);
        }
        return f;
    }

    public static WordFrequency LoadEnglish() => Parse(Resources.ReadLines("WinSpace.Data.frequency_dictionary_en.txt"));

    public void Add(string word, long count)
    {
        word = word.ToLowerInvariant();
        if (word.Length == 0) return;
        if (_counts.TryGetValue(word, out var existing))
        {
            if (count > existing) _counts[word] = count;
            return;
        }
        _counts[word] = count;
        if (!_byLength.TryGetValue(word.Length, out var bucket)) _byLength[word.Length] = bucket = new();
        bucket.Add(new(word, count));
    }

    public bool Contains(string word) => _counts.ContainsKey(word.ToLowerInvariant());

    public long CountOf(string word) => _counts.TryGetValue(word.ToLowerInvariant(), out var c) ? c : 0;

    /// <summary>Known words within <paramref name="maxDistance"/> edits, closest first, then most common first.</summary>
    public IReadOnlyList<Candidate> Lookup(string word, int maxDistance)
    {
        var w = word.ToLowerInvariant();
        var results = new List<Candidate>();
        var size = w.Length + maxDistance + 2;
        var rows = new int[3, size];

        for (var len = Math.Max(1, w.Length - maxDistance); len <= w.Length + maxDistance; len++)
        {
            if (!_byLength.TryGetValue(len, out var bucket)) continue;
            foreach (var (candidate, count) in bucket)
            {
                var d = Distance(w, candidate, maxDistance, rows);
                if (d > 0) results.Add(new Candidate(candidate, d, count));
            }
        }

        results.Sort((a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : b.Count.CompareTo(a.Count));
        return results;
    }

    /// <summary>
    /// Edit distance counting insert, delete, replace and swapping two neighbours as one edit each
    /// (optimal string alignment). Returns -1 when it is more than <paramref name="max"/>.
    /// </summary>
    public static int Distance(string a, string b, int max) => Distance(a, b, max, new int[3, Math.Max(a.Length, b.Length) + 2]);

    private static int Distance(string a, string b, int max, int[,] rows)
    {
        if (Math.Abs(a.Length - b.Length) > max) return -1;
        int n = a.Length, m = b.Length;
        if (rows.GetLength(1) < m + 1) rows = new int[3, m + 1];
        int prev2 = 0, prev = 1, cur = 2;
        for (var j = 0; j <= m; j++) rows[prev, j] = j;

        for (var i = 1; i <= n; i++)
        {
            rows[cur, 0] = i;
            var rowMin = i;
            for (var j = 1; j <= m; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var v = Math.Min(Math.Min(rows[prev, j] + 1, rows[cur, j - 1] + 1), rows[prev, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    v = Math.Min(v, rows[prev2, j - 2] + 1);
                rows[cur, j] = v;
                if (v < rowMin) rowMin = v;
            }
            if (rowMin > max) return -1;
            (prev2, prev, cur) = (prev, cur, prev2);
        }

        var result = rows[prev, m];
        return result <= max ? result : -1;
    }
}

/// <summary>Typos with their known fixes, from Wikipedia's list of common misspellings.</summary>
public static class CommonMisspellings
{
    /// <summary>Reads "typo->fix" or "typo->fix1, fix2" lines; '#' lines are comments.</summary>
    public static Dictionary<string, string[]> Parse(IEnumerable<string> lines)
    {
        var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var arrow = line.IndexOf("->", StringComparison.Ordinal);
            if (arrow <= 0) continue;
            var typo = line[..arrow].Trim();
            var fixes = line[(arrow + 2)..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (typo.Length == 0 || fixes.Length == 0) continue;
            map[typo] = fixes;
        }
        return map;
    }

    public static Dictionary<string, string[]> LoadEnglish() => Parse(Resources.ReadLines("WinSpace.Data.common_misspellings.txt"));
}

internal static class Resources
{
    public static IEnumerable<string> ReadLines(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing resource {name}");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line) yield return line;
    }
}
