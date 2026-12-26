namespace WinSpace.Core;

/// <summary>
/// Where the quick bar's search menu opens: below the bar if it fits there (or there's more room below),
/// otherwise above, so the bar itself never moves. The menu's height is capped to the room on that side.
/// </summary>
public static class MenuPlacement
{
    /// <summary>Height for the menu, in DIPs: about 6 rows. Longer lists scroll.</summary>
    public const double Preferred = 288;

    /// <summary>Never squeeze the menu below this; with less room it still opens on the roomier side.</summary>
    public const double Minimum = 160;

    public static (bool Above, double MaxHeight) Decide(double spaceAbove, double spaceBelow, double preferred = Preferred)
    {
        var above = spaceBelow < preferred && spaceAbove > spaceBelow;
        var room = above ? spaceAbove : spaceBelow;
        return (above, Math.Max(Minimum, Math.Min(preferred, room)));
    }
}
