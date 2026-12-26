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

    private static string Normalize(string? s) => (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u00A0', ' ').TrimEnd();
}
