namespace WinSpace.Core;

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

/// <summary>Geometry for the screenshot-around-the-cursor box, in physical pixels.</summary>
public static class CaptureMath
{
    public const int MinSize = 40;
    public const double StepFactor = 1.12;

    /// <summary>A box of the given size centred on the cursor, pushed inside <paramref name="bounds"/>.</summary>
    public static PixelRect CenterOn(int cursorX, int cursorY, int width, int height, PixelRect bounds)
    {
        width = Math.Clamp(width, Math.Min(MinSize, bounds.Width), bounds.Width);
        height = Math.Clamp(height, Math.Min(MinSize, bounds.Height), bounds.Height);
        var x = Math.Clamp(cursorX - width / 2, bounds.X, bounds.Right - width);
        var y = Math.Clamp(cursorY - height / 2, bounds.Y, bounds.Bottom - height);
        return new PixelRect(x, y, width, height);
    }

    /// <summary>Grows (positive notches) or shrinks the box by about 12% per wheel notch.</summary>
    public static (int Width, int Height) Resize(int width, int height, int notches, bool widthOnly = false, bool heightOnly = false)
    {
        var factor = Math.Pow(StepFactor, notches);
        var w = widthOnly || !heightOnly ? (int)Math.Round(width * factor) : width;
        var h = heightOnly || !widthOnly ? (int)Math.Round(height * factor) : height;
        if (notches > 0)
        {
            // Guarantee visible growth even for tiny boxes.
            if (w == width && (widthOnly || !heightOnly)) w++;
            if (h == height && (heightOnly || !widthOnly)) h++;
        }
        return (Math.Max(MinSize, w), Math.Max(MinSize, h));
    }

    public static string FileName(DateTime now) => $"Screenshot {now:yyyy-MM-dd HHmmss}.png";
}
