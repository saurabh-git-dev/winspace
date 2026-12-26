namespace WinSpace.Core;

/// <summary>When the panel's "Last screenshot" card is shown.</summary>
public static class LastShotCard
{
    /// <summary>How long after a shot the card stays up on its own.</summary>
    public static readonly TimeSpan ShowFor = TimeSpan.FromMinutes(15);

    /// <summary>
    /// The card shows a shot taken (or last edited) less than <see cref="ShowFor"/> ago,
    /// unless it was closed with × since then.
    /// </summary>
    public static bool IsVisible(DateTime? takenUtc, DateTime nowUtc, DateTime? closedUtc)
    {
        if (takenUtc is not { } taken) return false;
        if (closedUtc is { } closed && closed >= taken) return false;
        return nowUtc - taken < ShowFor;
    }
}
