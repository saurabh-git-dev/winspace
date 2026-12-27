using System.Text;
using System.Text.RegularExpressions;

namespace WinSpace.Core;

public enum Verdict
{
    /// <summary>One clear fix; apply without asking.</summary>
    Fixed,

    /// <summary>Several close fixes; ask the user.</summary>
    Choose,

    /// <summary>Looks wrong, but nothing close is known.</summary>
    NoSuggestion,
}

/// <param name="Source">Where the answer came from: "your typos", "common typo", "dictionary".</param>
public sealed record WordIssue(int Start, int Length, string Word, Verdict Verdict, string? Fix, IReadOnlyList<string> Choices, string Source);

public sealed record TextEdit(int Start, int Length, string Replacement);

/// <summary>
/// Decides, word by word, whether a word is fine, has one sure fix, or needs the user to choose.
/// Order: your never-change words, your own typos, known words, Wikipedia's common typos,
/// the Windows spell checker's opinion, then the closest common words.
/// </summary>
public sealed partial class SmartSpeller
{
    /// <summary>Each edit counts like a word being about 400 times rarer (e^6).</summary>
    public const double EditPenalty = 6.0;

    /// <summary>The best guess must beat the next one by about 20 times (e^3) to be applied without asking.</summary>
    public const double ConfidentGap = 3.0;

    public const int MaxChoices = 5;

    private readonly WordFrequency _words;
    private readonly IReadOnlyDictionary<string, string[]> _common;
    private readonly Dictionary<string, string> _userTypos;
    private readonly bool _userTyposWithDigits;
    private readonly HashSet<string> _ignore;
    private readonly Func<string, bool>? _isValidWord;
    private readonly Func<string, IReadOnlyList<string>>? _extraSuggestions;

    public SmartSpeller(
        WordFrequency words,
        IReadOnlyDictionary<string, string[]> common,
        IReadOnlyDictionary<string, string>? userTypos = null,
        IEnumerable<string>? ignoreWords = null,
        Func<string, bool>? isValidWord = null,
        Func<string, IReadOnlyList<string>>? extraSuggestions = null)
    {
        _words = words;
        _common = common;
        _userTypos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (from, to) in userTypos ?? new Dictionary<string, string>())
            if (!string.IsNullOrWhiteSpace(from) && !string.IsNullOrWhiteSpace(to)) _userTypos[from.Trim()] = to.Trim();
        _userTyposWithDigits = _userTypos.Keys.Any(k => k.Any(char.IsDigit));
        _ignore = new HashSet<string>((ignoreWords ?? Array.Empty<string>()).Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim()),
            StringComparer.OrdinalIgnoreCase);
        _isValidWord = isValidWord;
        _extraSuggestions = extraSuggestions;
    }

    public void Ignore(string word) => _ignore.Add(word.Trim());

    [GeneratedRegex(@"[\p{L}][\p{L}\p{M}'’]*")]
    private static partial Regex WordRegex();

    /// <summary>Problems in <paramref name="text"/>, in order. Correct words are not listed.</summary>
    public IReadOnlyList<WordIssue> Check(string text)
    {
        var issues = new List<WordIssue>();
        if (string.IsNullOrWhiteSpace(text)) return issues;
        foreach (Match m in WordRegex().Matches(text))
        {
            if (IsInsideCode(text, m.Index, m.Length)) continue;
            var issue = CheckWord(m.Value, m.Index);
            if (issue is not null) issues.Add(issue);
        }

        // Words with digits (ec2, s3, k8s) are normally left alone as code, but your own typo fixes still apply.
        if (_userTyposWithDigits)
        {
            foreach (Match m in WordWithDigitsRegex().Matches(text))
            {
                if (!m.Value.Any(char.IsDigit) || !_userTypos.TryGetValue(m.Value, out var mine) || m.Value == mine) continue;
                issues.Add(new WordIssue(m.Index, m.Length, m.Value, Verdict.Fixed, TextCorrector.MatchCase(m.Value, mine), new[] { mine }, "your typos"));
            }
            issues.Sort((a, b) => a.Start.CompareTo(b.Start));
        }
        return issues;
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}_./\\-])[\p{L}\p{N}]+(?![\p{L}\p{N}_/\\-]|\.[\p{L}\p{N}])")]
    private static partial Regex WordWithDigitsRegex();

    public WordIssue? CheckWord(string token, int start = 0)
    {
        var word = token.Replace('’', '\'').TrimEnd('\'');
        if (word.Length < 2) return null;
        if (_ignore.Contains(word)) return null;

        // ACRONYMS and camelCase/brand names (iPhone, WinSpace) are left alone.
        if (word.Length > 1 && word.All(c => !char.IsLetter(c) || char.IsUpper(c))) return null;
        if (word.Skip(1).Any(char.IsUpper)) return null;

        if (_userTypos.TryGetValue(word, out var mine))
            return new WordIssue(start, word.Length, word, Verdict.Fixed, TextCorrector.MatchCase(word, mine), new[] { mine }, "your typos");

        var lower = word.ToLowerInvariant();
        if (_words.Contains(lower)) return null;
        if (lower.EndsWith("'s") && _words.Contains(lower[..^2])) return null;

        // A missing apostrophe: "dont" → "don't", "theyre" → "they're" (keeps your short form, unlike "should not").
        var contraction = MissingApostrophe(lower);
        if (contraction is not null)
        {
            var fix = TextCorrector.MatchCase(word, contraction);
            return new WordIssue(start, word.Length, word, Verdict.Fixed, fix, new[] { fix }, "dictionary");
        }

        if (_common.TryGetValue(lower, out var fixes))
        {
            var ordered = fixes.OrderByDescending(f => _words.CountOf(f)).Select(f => TextCorrector.MatchCase(word, f)).ToList();
            return ordered.Count == 1
                ? new WordIssue(start, word.Length, word, Verdict.Fixed, ordered[0], ordered, "common typo")
                : new WordIssue(start, word.Length, word, Verdict.Choose, null, ordered, "common typo");
        }

        // Rare but real words, names and places: trust the Windows spell checker when it says "fine".
        if (_isValidWord?.Invoke(word) == true) return null;

        var maxDistance = lower.Length <= 4 ? 1 : 2;
        var candidates = _words.Lookup(lower, maxDistance).Take(40).ToList();
        foreach (var extra in _extraSuggestions?.Invoke(word) ?? Array.Empty<string>())
        {
            var e = extra.ToLowerInvariant();
            if (e.Contains(' ') || candidates.Any(c => c.Word == e)) continue;
            var d = WordFrequency.Distance(lower, e, 3);
            candidates.Add(new Candidate(e, d < 0 ? 3 : d, Math.Max(1, _words.CountOf(e))));
        }

        if (candidates.Count == 0)
            return new WordIssue(start, word.Length, word, Verdict.NoSuggestion, null, Array.Empty<string>(), "dictionary");

        var ranked = candidates
            .Select(c => (c.Word, Score: Score(c)))
            .OrderByDescending(x => x.Score)
            .ToList();

        var choices = ranked.Take(MaxChoices).Select(x => TextCorrector.MatchCase(word, x.Word)).ToList();
        var sure = ranked.Count == 1 || ranked[0].Score - ranked[1].Score >= ConfidentGap;
        return sure
            ? new WordIssue(start, word.Length, word, Verdict.Fixed, choices[0], choices, "dictionary")
            : new WordIssue(start, word.Length, word, Verdict.Choose, null, choices, "dictionary");
    }

    private static readonly string[] ContractionEnds = { "n't", "'re", "'ve", "'ll", "'m", "'d", "'s" };

    /// <summary>The common contraction this word is with its apostrophe left out, or null.</summary>
    private string? MissingApostrophe(string lower)
    {
        if (lower.Contains('\'')) return null;
        string? best = null;
        long bestCount = 0;
        foreach (var end in ContractionEnds)
        {
            var bare = end.Replace("'", "");
            if (!lower.EndsWith(bare) || lower.Length <= bare.Length) continue;
            var candidate = lower[..^bare.Length] + end;
            var count = _words.CountOf(candidate);
            if (count > bestCount)
            {
                best = candidate;
                bestCount = count;
            }
        }
        return bestCount >= 100_000 ? best : null; // only well-known contractions
    }

    /// <summary>How likely a candidate is what was meant: common words and fewer edits score higher.</summary>
    public static double Score(Candidate c) => Math.Log(c.Count + 1) - EditPenalty * c.Distance;

    /// <summary>
    /// True for words inside URLs, paths, emails, code and numbers (e.g. "exmaple.com", "my_var", "C:\temp"),
    /// which should never be "corrected". A full stop at the end of a word is normal text.
    /// </summary>
    public static bool IsInsideCode(string text, int start, int length)
    {
        var chunkStart = start;
        while (chunkStart > 0 && !char.IsWhiteSpace(text[chunkStart - 1])) chunkStart--;
        var chunkEnd = start + length;
        while (chunkEnd < text.Length && !char.IsWhiteSpace(text[chunkEnd])) chunkEnd++;
        var chunk = text[chunkStart..chunkEnd].TrimEnd('.', ',', ';', '!', '?', ')', '"', '\'', ':');
        chunk = chunk.TrimStart('(', '"', '\'');
        return chunk.IndexOfAny(new[] { '/', '\\', '@', '_', '=', '#', '<', '>', '{', '}', '[', ']', '|', '`' }) >= 0
               || chunk.Any(char.IsDigit)
               || chunk.Contains('.')
               || (chunk.Contains(':') && !chunk.EndsWith(':'));
    }

    /// <summary>Applies edits (non-overlapping) to text.</summary>
    public static string Apply(string text, IEnumerable<TextEdit> edits)
    {
        var sb = new StringBuilder(text);
        foreach (var e in edits.OrderByDescending(e => e.Start))
        {
            if (e.Start < 0 || e.Start + e.Length > sb.Length) continue;
            sb.Remove(e.Start, e.Length).Insert(e.Start, e.Replacement);
        }
        return sb.ToString();
    }
}
