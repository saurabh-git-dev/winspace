namespace WinSpace.Core;

/// <summary>
/// The chip that drops in at the top of the screen after a screenshot or a recording: where it sits,
/// how long it stays, and the path the capture flies along into its picture. All in physical pixels.
/// </summary>
public static class CaptureChip
{
    /// <summary>How long it stays when you leave it alone; a recording gets a little longer.</summary>
    public static TimeSpan HideAfter(bool video) => TimeSpan.FromSeconds(video ? 7 : 5);

    /// <summary>After the mouse leaves it, it waits this long before going.</summary>
    public static readonly TimeSpan AfterLeave = TimeSpan.FromSeconds(2);

    public const int Margin = 4; // the card window keeps its own room for the shadow below this

    /// <summary>Top centre of the work area (below any top taskbar), kept on screen.</summary>
    public static PixelRect Place(PixelRect work, int width, int height)
    {
        width = Math.Min(width, work.Width);
        height = Math.Min(height, work.Height);
        var x = work.X + (work.Width - width) / 2;
        var y = work.Y + Math.Min(Margin, Math.Max(0, work.Height - height));
        return new PixelRect(x, y, width, height);
    }

    /// <summary>An image of <paramref name="imageWidth"/>×<paramref name="imageHeight"/> fitted whole and centred in <paramref name="box"/>.</summary>
    public static PixelRect Fit(int imageWidth, int imageHeight, PixelRect box)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || box.Width <= 0 || box.Height <= 0) return box;
        var scale = Math.Min((double)box.Width / imageWidth, (double)box.Height / imageHeight);
        var w = Math.Max(1, (int)Math.Round(imageWidth * scale));
        var h = Math.Max(1, (int)Math.Round(imageHeight * scale));
        return new PixelRect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }

    /// <summary>
    /// Where the fly-in starts: the captured area, or (unknown, empty or off-screen) a large box in the
    /// middle of the work area with the image's shape.
    /// </summary>
    public static PixelRect Start(PixelRect? captured, PixelRect work, int imageWidth, int imageHeight)
    {
        if (captured is { Width: > 0, Height: > 0 } c && Overlaps(c, work)) return c;
        var box = new PixelRect(work.X + work.Width / 5, work.Y + work.Height / 5, work.Width * 3 / 5, work.Height * 3 / 5);
        return Fit(imageWidth, imageHeight, box);
    }

    /// <summary>The smallest box holding both: the window the fly-in is drawn in.</summary>
    public static PixelRect Around(PixelRect a, PixelRect b)
    {
        var x = Math.Min(a.X, b.X);
        var y = Math.Min(a.Y, b.Y);
        return new PixelRect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }

    /// <summary>
    /// The fly-in at <paramref name="t"/> (0 to 1, already eased): the box moves and shrinks from
    /// <paramref name="from"/> to <paramref name="to"/>.
    /// </summary>
    public static PixelRect At(PixelRect from, PixelRect to, double t)
    {
        t = Math.Clamp(t, 0, 1);
        int Lerp(int a, int b) => (int)Math.Round(a + (b - a) * t);
        return new PixelRect(Lerp(from.X, to.X), Lerp(from.Y, to.Y), Lerp(from.Width, to.Width), Lerp(from.Height, to.Height));
    }

    /// <summary>Ease in and out (slow, fast, slow), so the shrink feels like it settles into place.</summary>
    public static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    private static bool Overlaps(PixelRect a, PixelRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;
}
