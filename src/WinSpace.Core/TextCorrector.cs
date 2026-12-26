using System.Text;
using System.Text.RegularExpressions;

namespace WinSpace.Core;

/// <summary>What the spell checker recommends for one error (mirrors Windows' CORRECTIVE_ACTION).</summary>
public enum SpellAction
{
    None = 0,
    GetSuggestions = 1,
    Replace = 2,
    Delete = 3,
}

public readonly record struct SpellingIssue(int Start, int Length, SpellAction Action, string? Replacement);

/// <summary>A spell-check engine; the app uses the Windows one, tests use a fake.</summary>
public interface ISpellingProvider
{
    IReadOnlyList<SpellingIssue> Check(string text);
    IReadOnlyList<string> Suggest(string word);
}

public sealed class NoSpellingProvider : ISpellingProvider
{
    public static readonly NoSpellingProvider Instance = new();
    public IReadOnlyList<SpellingIssue> Check(string text) => Array.Empty<SpellingIssue>();
    public IReadOnlyList<string> Suggest(string word) => Array.Empty<string>();
}

public sealed record TextChange(string From, string To);

public sealed record CorrectionResult(string Text, IReadOnlyList<TextChange> Changes)
{
    public bool Changed => Changes.Count > 0;
}

/// <summary>Fixes typos: first from the user's own list, then with the spell checker's top suggestion.</summary>
public sealed partial class TextCorrector
{
    private readonly ISpellingProvider _provider;
    private readonly Dictionary<string, string> _typos;

    public TextCorrector(ISpellingProvider provider, IReadOnlyDictionary<string, string>? typos = null)
    {
        _provider = provider;
        _typos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (typos is null) return;
        foreach (var (from, to) in typos)
            if (!string.IsNullOrWhiteSpace(from) && to is not null) _typos[from.Trim()] = to;
    }

    [GeneratedRegex(@"[\p{L}\p{M}][\p{L}\p{M}'’]*")]
    private static partial Regex WordRegex();

    public CorrectionResult Correct(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new CorrectionResult(text ?? "", Array.Empty<TextChange>());

        var changes = new List<TextChange>();

        // 1. The user's own typo list, whole words only.
        text = WordRegex().Replace(text, m =>
        {
            if (!_typos.TryGetValue(m.Value, out var to)) return m.Value;
            var fixedWord = MatchCase(m.Value, to);
            if (fixedWord != m.Value) changes.Add(new TextChange(m.Value, fixedWord));
            return fixedWord;
        });

        // 2. The spell checker, applied from the end so earlier indexes stay valid.
        var issues = _provider.Check(text)
            .Where(i => i.Start >= 0 && i.Length > 0 && i.Start + i.Length <= text.Length)
            .OrderByDescending(i => i.Start)
            .ToList();

        var sb = new StringBuilder(text);
        var lastStart = int.MaxValue;
        var spellChanges = new List<TextChange>();
        foreach (var issue in issues)
        {
            if (issue.Start + issue.Length > lastStart) continue; // overlapping, skip
            var original = text.Substring(issue.Start, issue.Length);

            switch (issue.Action)
            {
                case SpellAction.Replace when !string.IsNullOrEmpty(issue.Replacement):
                    Apply(issue.Start, issue.Length, MatchCase(original, issue.Replacement!), original);
                    break;
                case SpellAction.GetSuggestions:
                    var best = _provider.Suggest(original).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
                    if (best is not null) Apply(issue.Start, issue.Length, MatchCase(original, best), original);
                    break;
                case SpellAction.Delete:
                    // Repeated word ("the the"): also drop the space before it.
                    var start = issue.Start;
                    var length = issue.Length;
                    if (start > 0 && char.IsWhiteSpace(text[start - 1])) { start--; length++; }
                    sb.Remove(start, length);
                    spellChanges.Add(new TextChange(original + " (repeated)", ""));
                    break;
            }
            lastStart = issue.Start;
        }

        spellChanges.Reverse();
        changes.AddRange(spellChanges);
        return new CorrectionResult(sb.ToString(), changes);

        void Apply(int start, int length, string replacement, string original)
        {
            if (replacement == original) return;
            sb.Remove(start, length).Insert(start, replacement);
            spellChanges.Add(new TextChange(original, replacement));
        }
    }

    /// <summary>Gives <paramref name="replacement"/> the capitalisation of <paramref name="original"/>: TEH→THE, Teh→The.</summary>
    public static string MatchCase(string original, string replacement)
    {
        if (original.Length == 0 || replacement.Length == 0) return replacement;
        var letters = original.Where(char.IsLetter).ToList();
        if (letters.Count > 1 && letters.All(char.IsUpper)) return replacement.ToUpperInvariant();
        if (char.IsUpper(original[0]) && char.IsLower(replacement[0]))
            return char.ToUpperInvariant(replacement[0]) + replacement[1..];
        return replacement;
    }

    /// <summary>Splits "word  " into ("word", "  ") so trailing spaces survive the fix.</summary>
    public static (string Body, string Trailing) SplitTrailingWhitespace(string text)
    {
        var end = text.Length;
        while (end > 0 && char.IsWhiteSpace(text[end - 1])) end--;
        return (text[..end], text[end..]);
    }

    /// <summary>
    /// True when Ctrl+C copied a whole line although nothing was selected (VS Code and other editors do this):
    /// a single line ending in a line break.
    /// </summary>
    public static bool LooksLikeWholeLineCopy(string copied)
    {
        if (!copied.EndsWith('\n')) return false;
        var body = copied.TrimEnd('\r', '\n');
        return !body.Contains('\n');
    }
}
