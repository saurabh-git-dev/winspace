using System.Text.RegularExpressions;

namespace WinSpace.Core;

/// <summary>
/// Wildcards in search: <c>*</c> is any run of characters, <c>?</c> is one character.
/// A pattern can match anywhere in a name ("report*2024" finds "old_report_q1_2024.xlsx"), except that one
/// ending in an extension must end the name ("*.pdf" finds "report.pdf", not "report.pdf.bak").
/// Several words must all match, as in normal search.
/// </summary>
public static class Wildcard
{
    public static bool Has(string? query) => query is not null && query.IndexOfAny(new[] { '*', '?' }) >= 0;

    /// <summary>A matcher for the whole query, or null when it has no wildcards (or nothing to match).</summary>
    public static Func<string, bool>? Matcher(string? query)
    {
        if (!Has(query)) return null;
        var words = Words(query!);
        if (words.Length == 0) return null;
        var patterns = words.Select(ToRegex).ToArray();
        return name => patterns.All(p => p.IsMatch(name));
    }

    public static string[] Words(string query) =>
        query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => w.Trim('*', '?').Length > 0).ToArray();

    /// <summary>The longest plain piece of the query (no wildcards), to find candidates fast. Empty if none.</summary>
    public static string LongestLiteral(string query) =>
        Words(query).SelectMany(w => w.Split('*', '?')).OrderByDescending(p => p.Length).FirstOrDefault() ?? "";

    public static Regex ToRegex(string word)
    {
        var body = Regex.Escape(word).Replace(@"\*", ".*").Replace(@"\?", ".");
        // "*.pdf", "report*.xlsx": an extension at the end means the name ends there.
        var last = word.Split('*', '?').Last();
        var endsWithExtension = last.StartsWith('.') && last.Length > 1 && last.Skip(1).All(char.IsLetterOrDigit);
        return new Regex(body + (endsWithExtension ? "$" : ""), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
