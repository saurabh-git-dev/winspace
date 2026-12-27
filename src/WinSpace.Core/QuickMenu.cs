namespace WinSpace.Core;

/// <summary>Loose type-to-filter for the quick bar's Projects & folders menu.</summary>
public static class QuickMenu
{
    /// <summary>
    /// Entries matching every word of <paramref name="query"/>, best first. A word matches when its letters
    /// appear in order in the name or path, with gaps allowed ("wnsp" finds "winspace").
    /// Exact starts and whole substrings rank above scattered letters, names above paths.
    /// An empty query keeps everything in its original order.
    /// </summary>
    public static IReadOnlyList<T> Filter<T>(IEnumerable<T> items, Func<T, string> name, Func<T, string> path, string? query)
    {
        var list = items.ToList();
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return list;

        return list
            .Select((item, index) => (item, index, score: Score(name(item), path(item), words)))
            .Where(x => x.score >= 0)
            .OrderBy(x => x.score)
            .ThenBy(x => x.index)
            .Select(x => x.item)
            .ToList();
    }

    /// <summary>Lower is better; -1 means no match.</summary>
    public static int Score(string name, string path, string[] words)
    {
        var total = 0;
        foreach (var w in words)
        {
            var best = WordScore(name, w);
            var inPath = WordScore(path, w);
            if (inPath < int.MaxValue) best = Math.Min(best, 40 + inPath);
            if (best == int.MaxValue) return -1;
            total += best;
        }
        return total;
    }

    /// <summary>How well one typed word fits one text: 0 best, int.MaxValue for no match.</summary>
    private static int WordScore(string text, string w)
    {
        if (text.StartsWith(w, StringComparison.OrdinalIgnoreCase)) return 0;
        var at = text.IndexOf(w, StringComparison.OrdinalIgnoreCase);
        if (at > 0) return IsWordStart(text, at) ? 2 : 5;
        // Dashes, dots and spaces ignored: "7z" for "7-Zip", "apiserver" for "api-server".
        if (Squeezed(text).StartsWith(Squeezed(w), StringComparison.OrdinalIgnoreCase) && Squeezed(w).Length > 0) return 3;
        // Near misses, after exact text: a slip of the keyboard ("portk" for "Portal"), then a sound-alike ("fone" for "Phone").
        if (Typo.Near(text, w)) return 6;
        if (Phonetic.Near(text, w)) return 7;

        // Letters in order with gaps: score by how spread out they are; landing on word starts helps.
        var pos = -1;
        var gaps = 0;
        var starts = 0;
        foreach (var ch in w)
        {
            var next = IndexOfIgnoreCase(text, ch, pos + 1);
            if (next < 0) return int.MaxValue;
            if (pos >= 0) gaps += next - pos - 1;
            if (IsWordStart(text, next)) starts++;
            pos = next;
        }
        return Math.Max(8, 10 + Math.Min(gaps, 25) - Math.Min(starts, 5)); // always below the near misses
    }

    private static string Squeezed(string s)
    {
        var b = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s)
            if (char.IsLetterOrDigit(ch)) b.Append(ch);
        return b.ToString();
    }

    private static int IndexOfIgnoreCase(string text, char ch, int from)
    {
        var lower = char.ToLowerInvariant(ch);
        for (var i = from; i < text.Length; i++)
            if (char.ToLowerInvariant(text[i]) == lower) return i;
        return -1;
    }

    private static bool IsWordStart(string text, int i) =>
        i == 0 || !char.IsLetterOrDigit(text[i - 1]) || (char.IsUpper(text[i]) && char.IsLower(text[i - 1]));
}
