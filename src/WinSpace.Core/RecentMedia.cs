namespace WinSpace.Core;

/// <summary>A screenshot or recording in the panel's recent list.</summary>
public sealed record MediaFile(string Path, DateTime CreatedUtc, bool IsVideo);

/// <summary>
/// The panel's recent list: your newest screenshots and recordings, newest first, each shown for
/// <see cref="LastShotCard.ShowFor"/> after it was made. Closing one hides only that one: an older file
/// never moves up into its place.
/// </summary>
public static class RecentMedia
{
    public const int Max = 5;

    public static IReadOnlyList<MediaFile> Visible(IEnumerable<MediaFile> files, DateTime nowUtc, ISet<string> closed, int max = Max) =>
        files
            .Where(f => nowUtc - f.CreatedUtc < LastShotCard.ShowFor && f.CreatedUtc <= nowUtc + TimeSpan.FromMinutes(1))
            .OrderByDescending(f => f.CreatedUtc)
            .Take(max) // the newest five first, then closed ones drop out: nothing older takes their place
            .Where(f => !closed.Contains(f.Path))
            .ToList();

    /// <summary>"Today 18:40", "Yesterday 09:05", "Mon 3 Nov 14:00".</summary>
    public static string When(DateTime local, DateTime today) =>
        (local.Date == today ? "Today" : local.Date == today.AddDays(-1) ? "Yesterday" : local.ToString("ddd d MMM", System.Globalization.CultureInfo.InvariantCulture))
        + $" {local:HH:mm}";
}
