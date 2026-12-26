namespace WinSpace.Core;

/// <summary>The screenshot folder: finding the newest shot and deleting old ones.</summary>
public static class ScreenshotStore
{
    public const string OldDefaultFolder = @"%USERPROFILE%\Pictures\Screenshots\WinSpace";
    public const string DefaultFolder = @"%USERPROFILE%\.winspace\screenshots";

    public static string? Latest(string folder, string pattern = "*.png")
    {
        if (!Directory.Exists(folder)) return null;
        return new DirectoryInfo(folder).EnumerateFiles(pattern)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault()?.FullName;
    }

    /// <summary>Deletes PNGs older than <paramref name="days"/> days. Returns how many were deleted. 0 or less keeps everything.</summary>
    public static int DeleteOlderThan(string folder, int days, DateTime utcNow, string pattern = "*.png")
    {
        if (days <= 0 || !Directory.Exists(folder)) return 0;
        var cutoff = utcNow - TimeSpan.FromDays(days);
        var deleted = 0;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles(pattern))
        {
            if (file.LastWriteTimeUtc >= cutoff) continue;
            try
            {
                file.Delete();
                deleted++;
            }
            catch (IOException)
            {
                // Open in another app; try again next time.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return deleted;
    }
}

public static class RectMath
{
    /// <summary>The rectangle between two drag points, kept inside a width x height image.</summary>
    public static PixelRect FromDrag(double x1, double y1, double x2, double y2, int width, int height)
    {
        var left = (int)Math.Floor(Math.Clamp(Math.Min(x1, x2), 0, width));
        var top = (int)Math.Floor(Math.Clamp(Math.Min(y1, y2), 0, height));
        var right = (int)Math.Ceiling(Math.Clamp(Math.Max(x1, x2), 0, width));
        var bottom = (int)Math.Ceiling(Math.Clamp(Math.Max(y1, y2), 0, height));
        return new PixelRect(left, top, right - left, bottom - top);
    }
}
