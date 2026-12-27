namespace WinSpace.Core;

/// <summary>
/// Forgives small typing slips in search: "portk" finds "Portal", "dokcer" finds "Docker". What you typed is
/// compared with the start of each word in the name, allowing one wrong, missing, extra or swapped letter
/// (two from eight letters on). Short words (under four letters) must match exactly: too much would fit.
/// </summary>
public static class Typo
{
    public const int MinLength = 4;

    /// <summary>Slips allowed for a typed word of this length.</summary>
    public static int Allowed(int length) => length < MinLength ? 0 : length < 8 ? 1 : 2;

    /// <summary>Whether <paramref name="typed"/> is a near miss for the start of some word in <paramref name="text"/>.</summary>
    public static bool Near(ReadOnlySpan<char> text, string typed)
    {
        var allowed = Allowed(typed.Length);
        if (allowed == 0 || text.Length < typed.Length - allowed) return false;
        foreach (var ch in typed)
            if (char.IsWhiteSpace(ch)) return false; // one word at a time
        Span<int> rows = stackalloc int[3 * (typed.Length + allowed + 2)];
        var first = char.ToLowerInvariant(typed[0]);
        var second = char.ToLowerInvariant(typed[1]);
        for (var i = 0; i < text.Length; i++)
        {
            if (!IsWordStart(text, i)) continue;
            // One slip can't change both of the first two letters: a quick no for most words.
            var start = char.ToLowerInvariant(text[i]);
            var next = i + 1 < text.Length ? char.ToLowerInvariant(text[i + 1]) : '\0';
            if (start != first && start != second && next != first && next != second) continue;
            var rest = text[i..];
            // The typed word against this word start, cut to every length it could be with the slips allowed.
            for (var len = typed.Length - allowed; len <= typed.Length + allowed; len++)
            {
                if (len < 1 || len > rest.Length) continue;
                if (Distance(rest[..len], typed, allowed, rows) <= allowed) return true;
            }
        }
        return false;
    }

    /// <summary>Optimal string alignment distance (letters changed, added, removed or swapped), ignoring case; stops past <paramref name="max"/>.</summary>
    public static int Distance(ReadOnlySpan<char> a, ReadOnlySpan<char> b, int max, Span<int> scratch = default)
    {
        if (Math.Abs(a.Length - b.Length) > max) return max + 1;
        var width = b.Length + 1;
        if (scratch.Length < 3 * width) scratch = new int[3 * width];
        var before = scratch[..width];
        var prev = scratch.Slice(width, width);
        var cur = scratch.Slice(2 * width, width);
        for (var j = 0; j < width; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            var rowBest = cur[0];
            var ai = char.ToLowerInvariant(a[i - 1]);
            for (var j = 1; j < width; j++)
            {
                var bj = char.ToLowerInvariant(b[j - 1]);
                var cost = ai == bj ? 0 : 1;
                var v = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + cost);
                if (i > 1 && j > 1 && ai == char.ToLowerInvariant(b[j - 2]) && char.ToLowerInvariant(a[i - 2]) == bj)
                    v = Math.Min(v, before[j - 2] + 1);
                cur[j] = v;
                rowBest = Math.Min(rowBest, v);
            }
            if (rowBest > max) return max + 1;
            // Rotate rows: before <- prev <- cur.
            prev.CopyTo(before);
            cur.CopyTo(prev);
        }
        return prev[b.Length];
    }

    private static bool IsWordStart(ReadOnlySpan<char> text, int i) =>
        i == 0 || !char.IsLetterOrDigit(text[i - 1]) || (char.IsUpper(text[i]) && char.IsLower(text[i - 1]));
}
