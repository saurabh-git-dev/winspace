namespace WinSpace.Core;

/// <summary>
/// Decides when the mouse has rested long enough to look at the word under it.
/// Fires once per rest; the mouse must move before it can fire again.
/// </summary>
public sealed class HoverTracker
{
    public HoverTracker(int delayMs, int tolerancePx = 3)
    {
        DelayMs = delayMs;
        TolerancePx = tolerancePx;
    }

    public int DelayMs { get; set; }
    public int TolerancePx { get; }

    private int _x, _y;
    private long _since;
    private bool _has, _fired;

    /// <returns>True exactly once when the mouse has stayed within the tolerance for the delay.</returns>
    public bool Update(int x, int y, long nowMs)
    {
        if (!_has || Math.Abs(x - _x) > TolerancePx || Math.Abs(y - _y) > TolerancePx)
        {
            _x = x;
            _y = y;
            _since = nowMs;
            _has = true;
            _fired = false;
            return false;
        }
        if (_fired || nowMs - _since < DelayMs) return false;
        _fired = true;
        return true;
    }

    /// <summary>Forget the current rest, e.g. after a pop-up closes, so a fresh rest is needed.</summary>
    public void Reset() => _has = false;
}

public static class HoverText
{
    /// <summary>
    /// The word inside text an app reports for "the word under the mouse", which often includes
    /// a trailing space or punctuation. Returns null when there is no single checkable word.
    /// </summary>
    /// <param name="lead">Characters to drop at the start.</param>
    /// <param name="trail">Characters to drop at the end.</param>
    public static string? CoreWord(string? raw, out int lead, out int trail)
    {
        lead = trail = 0;
        if (string.IsNullOrEmpty(raw)) return null;
        var start = 0;
        while (start < raw.Length && !char.IsLetter(raw[start])) start++;
        var end = raw.Length;
        while (end > start && !char.IsLetter(raw[end - 1])) end--;
        if (end <= start) return null;
        var word = raw[start..end];
        if (word.Length < 2 || word.Length > 40) return null;
        if (word.Any(c => !(char.IsLetter(c) || c is '\'' or '’' || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark)))
            return null; // "hello world", "foo-bar", "a1b": not one plain word
        lead = start;
        trail = raw.Length - end;
        return word;
    }

    /// <summary>True when (x, y) lies inside the rectangle grown by <paramref name="margin"/> on every side.</summary>
    public static bool IsNear(double left, double top, double right, double bottom, double x, double y, double margin) =>
        x >= left - margin && x <= right + margin && y >= top - margin && y <= bottom + margin;
}
