namespace WinSpace.Core;

public enum ReviewKind
{
    /// <summary>One sure spelling fix.</summary>
    Spelling,

    /// <summary>A spelling fix where the choices are close.</summary>
    Unsure,

    /// <summary>A grammar or style point from Harper.</summary>
    Grammar,
}

/// <summary>A grammar finding from Harper, already turned into offsets in the checked text.</summary>
public sealed record GrammarFinding(int Start, int Length, string Message, IReadOnlyList<string> Suggestions, string Rule = "");

/// <summary>One marked spot in the review card.</summary>
public sealed class ReviewItem
{
    public ReviewItem(int start, int length, string original, ReviewKind kind, string message, IReadOnlyList<string> choices)
    {
        Start = start;
        Length = length;
        Original = original;
        Kind = kind;
        Message = message;
        Choices = choices;
        // Sure fixes and grammar suggestions start applied; unsure words start on the most likely choice
        // but are shown as "check this"; findings with nothing to suggest keep the text.
        Selected = choices.Count > 0 ? 0 : -1;
    }

    public int Start { get; }
    public int Length { get; }
    public string Original { get; }
    public ReviewKind Kind { get; }
    public string Message { get; }
    public IReadOnlyList<string> Choices { get; }

    /// <summary>Index into <see cref="Choices"/>, or -1 to keep the original.</summary>
    public int Selected { get; set; }

    public string Current => Selected >= 0 && Selected < Choices.Count ? Choices[Selected] : Original;
    public bool Changed => Current != Original;
}

/// <summary>Everything the review card shows for one piece of text.</summary>
public sealed class ReviewModel
{
    public ReviewModel(string text, IReadOnlyList<ReviewItem> items)
    {
        Text = text;
        Items = items;
    }

    public string Text { get; }
    public IReadOnlyList<ReviewItem> Items { get; }

    /// <summary>True when there is nothing to ask: every item is a sure spelling fix.</summary>
    public bool AllSure => Items.All(i => i.Kind == ReviewKind.Spelling);

    /// <summary>A rewrite of the whole text ("Improve writing"); when set, it replaces the text instead of the fixes.</summary>
    public string? Rewrite { get; set; }

    /// <summary>The text with the chosen fixes, before any rewrite.</summary>
    public string Fixed() => SmartSpeller.Apply(Text, Items.Where(i => i.Changed).Select(i => new TextEdit(i.Start, i.Length, i.Current)));

    public string Result() => Rewrite ?? Fixed();

    /// <summary>The chosen fixes (or the rewrite), as edits to <see cref="Text"/>.</summary>
    public IEnumerable<TextEdit> Edits() => Rewrite is not null
        ? new[] { new TextEdit(0, Text.Length, Rewrite) }
        : Items.Where(i => i.Changed).Select(i => new TextEdit(i.Start, i.Length, i.Current));

    public IEnumerable<string> ChangeSummary() => Rewrite is not null ? new[] { "Improved" } : Items.Where(i => i.Changed).Select(i => $"{i.Original.Trim()} → {i.Current.Trim()}");

    /// <summary>
    /// Combines spelling issues and grammar findings. Where they overlap, spelling wins (it is more specific);
    /// Harper's own spelling findings are dropped since WinSpace's speller already covers words.
    /// </summary>
    public static ReviewModel Build(string text, IEnumerable<WordIssue> spelling, IEnumerable<GrammarFinding> grammar)
    {
        var items = new List<ReviewItem>();
        foreach (var s in spelling)
        {
            var kind = s.Verdict == Verdict.Fixed ? ReviewKind.Spelling : ReviewKind.Unsure;
            var message = s.Verdict switch
            {
                Verdict.Fixed => "Spelling",
                Verdict.Choose => "Spelling: pick the word you meant",
                _ => "Not in the dictionary",
            };
            var choices = s.Verdict == Verdict.Fixed && s.Fix is not null ? new[] { s.Fix } : s.Choices;
            items.Add(new ReviewItem(s.Start, s.Length, text.Substring(s.Start, s.Length), kind, message, choices));
        }

        foreach (var g in grammar)
        {
            if (g.Start < 0 || g.Length < 0 || g.Start + g.Length > text.Length) continue;
            if (g.Rule.Contains("Spell", StringComparison.OrdinalIgnoreCase)) continue;
            if (items.Any(i => Overlaps(i.Start, i.Length, g.Start, g.Length))) continue;
            var original = text.Substring(g.Start, g.Length);
            var suggestions = g.Suggestions.Where(s => s != original).Distinct().Take(SmartSpeller.MaxChoices).ToList();
            items.Add(new ReviewItem(g.Start, g.Length, original, ReviewKind.Grammar, g.Message, suggestions));
        }

        return new ReviewModel(text, items.OrderBy(i => i.Start).ToList());
    }

    private static bool Overlaps(int aStart, int aLength, int bStart, int bLength) =>
        aStart < bStart + Math.Max(1, bLength) && bStart < aStart + Math.Max(1, aLength);
}
