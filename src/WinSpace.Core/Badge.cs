namespace WinSpace.Core;

/// <summary>Where the badge sits, measured from the text box's bottom-right corner to the badge's centre (pixels).</summary>
public sealed class BadgeOffset
{
    public int X { get; set; } = -16;
    public int Y { get; set; } = -16;
}

public enum BadgeTone
{
    /// <summary>Checking the text right now.</summary>
    Checking,

    /// <summary>No problems found.</summary>
    Clean,

    /// <summary>At least one spelling problem (amber).</summary>
    Spelling,

    /// <summary>Only grammar points (blue).</summary>
    Grammar,

    /// <summary>The box holds more text than the badge checks.</summary>
    TooLong,
}

public static class Badge
{
    /// <summary>The badge can be dragged up to this far outside the box.</summary>
    public const int Reach = 48;

    /// <summary>Longest text the badge checks; longer boxes say "select text first".</summary>
    public const int MaxChars = 5000;

    /// <summary>Badge centre for a box (screen pixels) and a saved offset, kept on or near the box.</summary>
    public static (int X, int Y) Center(int left, int top, int right, int bottom, BadgeOffset? offset)
    {
        offset ??= new BadgeOffset();
        return (Math.Clamp(right + offset.X, left - Reach, right + Reach), Math.Clamp(bottom + offset.Y, top - Reach, bottom + Reach));
    }

    /// <summary>The offset to save after the badge was dropped at (x, y).</summary>
    public static BadgeOffset OffsetFor(int left, int top, int right, int bottom, int x, int y)
    {
        x = Math.Clamp(x, left - Reach, right + Reach);
        y = Math.Clamp(y, top - Reach, bottom + Reach);
        return new BadgeOffset { X = x - right, Y = y - bottom };
    }

    public static (int Count, BadgeTone Tone) Summarize(ReviewModel model)
    {
        var count = model.Items.Count;
        if (count == 0) return (0, BadgeTone.Clean);
        return model.Items.Any(i => i.Kind != ReviewKind.Grammar) ? (count, BadgeTone.Spelling) : (count, BadgeTone.Grammar);
    }

    /// <summary>Worth checking: at least a couple of letters.</summary>
    public static bool HasWords(string? text) => text is not null && text.Count(char.IsLetter) >= 2;

    /// <summary>Same text, ignoring line-ending style and trailing spaces/new lines (copying changes those).</summary>
    public static bool SameText(string? a, string? b) => Normalize(a) == Normalize(b);

    /// <summary>
    /// Applies edits made against <paramref name="reviewed"/> (the box's text as read) to <paramref name="copied"/>
    /// (the same box as copied to the clipboard). Rich editors copy line breaks and spacing their own way
    /// (blank lines between paragraphs, zero-width characters), so the two are lined up on everything else;
    /// null when they differ in anything but spacing and invisible characters.
    /// </summary>
    public static string? Rebase(string reviewed, string? copied, IEnumerable<TextEdit> edits)
    {
        if (copied is null) return null;
        // For each reviewed character, the range it covers in the copied text (empty where only one side has a space).
        var from = new int[reviewed.Length];
        var to = new int[reviewed.Length];
        int i = 0, j = 0;
        while (i < reviewed.Length || j < copied.Length)
        {
            if (i < reviewed.Length && j < copied.Length && Same(reviewed[i], copied[j]))
            {
                from[i] = j; to[i] = j + 1;
                i++; j++;
            }
            else if (j < copied.Length && Skippable(copied[j])) j++;
            else if (i < reviewed.Length && Skippable(reviewed[i]))
            {
                from[i] = j; to[i] = j;
                i++;
            }
            else return null;
        }

        var moved = new List<TextEdit>();
        foreach (var e in edits)
        {
            if (e.Start < 0 || e.Length < 0 || e.Start + e.Length > reviewed.Length) return null;
            int start, end;
            if (e.Length == 0) start = end = e.Start == 0 ? 0 : e.Start == reviewed.Length ? to[^1] : from[e.Start];
            else
            {
                start = from[e.Start];
                end = to[e.Start + e.Length - 1];
            }
            moved.Add(new TextEdit(start, end - start, e.Replacement));
        }
        return SmartSpeller.Apply(copied, moved);
    }

    private static bool Same(char a, char b) => a == b || (Space(a) && Space(b));

    private static bool Space(char c) => c is ' ' or '\u00A0' or '\t';

    private static bool Skippable(char c) =>
        char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;

    private static string Normalize(string? s) => (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u00A0', ' ').TrimEnd();
}
