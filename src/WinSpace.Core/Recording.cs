namespace WinSpace.Core;

/// <summary>What the record button records: a drawn area, one app window, one display, or all displays.</summary>
public enum RecordMode { Area, Window, Screen, AllScreens }

/// <summary>The side of the recorded area the controls sit on.</summary>
public enum HudEdge { Top, Bottom, Left, Right, Inside }

/// <summary>Where the recording controls go: top-left corner, laid out as a column or a row, and on which side.</summary>
public readonly record struct HudSpot(int X, int Y, bool Vertical, HudEdge Edge);

public sealed class RecordingConfig
{
    public string SaveFolder { get; set; } = RecordingMath.DefaultFolder;

    /// <summary>Frames per second: 30 or 60 are sensible; kept between 5 and 60.</summary>
    public int Fps { get; set; } = 30;

    /// <summary>Copy the finished MP4 to the clipboard as a file, ready to paste into chat or a folder.</summary>
    public bool CopyToClipboard { get; set; } = true;

    /// <summary>After a recording, a small card drops in at the top of the screen to play, copy or find it.</summary>
    public bool ShowChip { get; set; } = true;

    public bool ShowCursor { get; set; } = true;

    /// <summary>Start recordings with the microphone on. Off by default; switch it on the timer while recording.</summary>
    public bool Microphone { get; set; }

    /// <summary>Start recordings with the PC's own sound (what the speakers play) on. Off by default.</summary>
    public bool SystemSound { get; set; }

    /// <summary>Turning the microphone or PC sound on while recording asks first (the question stays out of the recording).</summary>
    public bool ConfirmSound { get; set; } = true;

    /// <summary>Recordings older than this many days are deleted. 0 keeps them forever.</summary>
    public int KeepDays { get; set; } = 7;

    /// <summary>The last area you drew, for "Last area" in the record menu. Null until you record one.</summary>
    public RecordArea? LastArea { get; set; }
}

/// <summary>A drawn recording area: which display (by its bounds) and the box on it, in physical pixels.</summary>
public sealed class RecordArea
{
    public int DisplayX { get; set; }
    public int DisplayY { get; set; }
    public int DisplayWidth { get; set; }
    public int DisplayHeight { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    public static RecordArea From(PixelRect display, PixelRect area) => new()
    {
        DisplayX = display.X, DisplayY = display.Y, DisplayWidth = display.Width, DisplayHeight = display.Height,
        X = area.X, Y = area.Y, Width = area.Width, Height = area.Height,
    };

    /// <summary>
    /// The display and box to use now: the same display if it is still there (else null), and the box kept on it.
    /// </summary>
    public (PixelRect Display, PixelRect Area)? Resolve(IEnumerable<PixelRect> displays)
    {
        if (Width <= 0 || Height <= 0) return null;
        var list = displays.ToList();
        var candidates = new List<PixelRect>(list);
        // A box across displays was saved against all of them together.
        if (list.Count > 1) candidates.Add(RecordingMath.Union(list));
        var display = candidates.Cast<PixelRect?>().FirstOrDefault(d => d!.Value == new PixelRect(DisplayX, DisplayY, DisplayWidth, DisplayHeight))
            // Else the display at the same place, if its size changed.
            ?? list.Cast<PixelRect?>().FirstOrDefault(d => d!.Value.X == DisplayX && d.Value.Y == DisplayY);
        if (display is not { } found) return null;
        return (found, RecordingMath.Fit(new PixelRect(X, Y, Width, Height), found.Width, found.Height));
    }

    public string Describe() => $"{Width} × {Height}";
}

/// <summary>Sizes, names and numbers for screen recordings.</summary>
public static class RecordingMath
{
    public const string DefaultFolder = @"%USERPROFILE%\.winspace\recordings";

    /// <summary>A drag shorter than this (physical pixels, either way) is a click: record the whole display.</summary>
    public const int ClickSlop = 8;

    /// <summary>The smallest area worth recording; smaller drags grow to this around their centre.</summary>
    public const int MinSize = 64;

    public static bool IsClick(double x1, double y1, double x2, double y2) =>
        Math.Abs(x2 - x1) < ClickSlop && Math.Abs(y2 - y1) < ClickSlop;

    /// <summary>
    /// The area to record inside a <paramref name="screenWidth"/> x <paramref name="screenHeight"/> display:
    /// kept on the display, at least <see cref="MinSize"/>, with an even width and height (the video encoder needs that).
    /// </summary>
    public static PixelRect Fit(PixelRect area, int screenWidth, int screenHeight)
    {
        var w = Math.Clamp(area.Width, Math.Min(MinSize, screenWidth), screenWidth);
        var h = Math.Clamp(area.Height, Math.Min(MinSize, screenHeight), screenHeight);
        // Grow small areas around their centre.
        var x = area.X - (w - area.Width) / 2;
        var y = area.Y - (h - area.Height) / 2;
        w -= w % 2;
        h -= h % 2;
        x = Math.Clamp(x, 0, screenWidth - w);
        y = Math.Clamp(y, 0, screenHeight - h);
        return new PixelRect(x, y, w, h);
    }

    /// <summary>The whole display, trimmed to even sizes.</summary>
    public static PixelRect Whole(int screenWidth, int screenHeight) =>
        new(0, 0, screenWidth - screenWidth % 2, screenHeight - screenHeight % 2);

    /// <summary>
    /// Where the recording pill goes (screen pixels): centred above the area, else below it, else inside its top
    /// (the pill is left out of the recording, so that's fine). Always on the display.
    /// </summary>
    public static (int X, int Y) HudPosition(PixelRect area, PixelRect screen, int width, int height, int gap = 8)
    {
        var x = Math.Clamp(area.X + area.Width / 2 - width / 2, screen.X, Math.Max(screen.X, screen.Right - width));
        if (area.Y - gap - height >= screen.Y) return (x, area.Y - gap - height);
        if (area.Bottom + gap + height <= screen.Bottom) return (x, area.Bottom + gap);
        return (x, area.Y + gap);
    }

    /// <summary>
    /// Where the recording controls go, in physical pixels, outside the recorded area's outline where there is room:
    /// a row above or below, else a column to the right or left, else a row inside the top.
    /// With <paramref name="edge"/> (the mouse touched that side of the outline) they go on that side, centred on
    /// <paramref name="along"/> (the mouse's x for top/bottom, y for left/right).
    /// </summary>
    /// <param name="row">The controls' size laid out as a row.</param>
    /// <param name="column">Their size laid out as a column.</param>
    public static HudSpot PlaceHud(PixelRect area, PixelRect screen, (int W, int H) row, (int W, int H) column,
        HudEdge? edge = null, int along = 0, int gap = 8)
    {
        int RowX(int center) => Math.Clamp(center - row.W / 2, screen.X, Math.Max(screen.X, screen.Right - row.W));
        int ColumnY(int center) => Math.Clamp(center - column.H / 2, screen.Y, Math.Max(screen.Y, screen.Bottom - column.H));
        bool FitsAbove() => area.Y - gap - row.H >= screen.Y;
        bool FitsBelow() => area.Bottom + gap + row.H <= screen.Bottom;
        bool FitsRight() => area.Right + gap + column.W <= screen.Right;
        bool FitsLeft() => area.X - gap - column.W >= screen.X;

        if (edge is { } e)
        {
            switch (e)
            {
                case HudEdge.Top:
                    return FitsAbove() ? new(RowX(along), area.Y - gap - row.H, false, HudEdge.Top) : new(RowX(along), area.Y + gap, false, HudEdge.Inside);
                case HudEdge.Bottom:
                    return FitsBelow() ? new(RowX(along), area.Bottom + gap, false, HudEdge.Bottom) : new(RowX(along), area.Bottom - gap - row.H, false, HudEdge.Inside);
                case HudEdge.Right:
                    return FitsRight() ? new(area.Right + gap, ColumnY(along), true, HudEdge.Right) : new(area.Right - gap - column.W, ColumnY(along), true, HudEdge.Inside);
                case HudEdge.Left:
                    return FitsLeft() ? new(area.X - gap - column.W, ColumnY(along), true, HudEdge.Left) : new(area.X + gap, ColumnY(along), true, HudEdge.Inside);
            }
        }

        var midX = area.X + area.Width / 2;
        var midY = area.Y + area.Height / 2;
        if (FitsAbove()) return new(RowX(midX), area.Y - gap - row.H, false, HudEdge.Top);
        if (FitsBelow()) return new(RowX(midX), area.Bottom + gap, false, HudEdge.Bottom);
        if (FitsRight()) return new(area.Right + gap, ColumnY(midY), true, HudEdge.Right);
        if (FitsLeft()) return new(area.X - gap - column.W, ColumnY(midY), true, HudEdge.Left);
        return new(RowX(midX), area.Y + gap, false, HudEdge.Inside);
    }

    /// <summary>
    /// Which side of the outline (the area's edge) the mouse is on, within <paramref name="reach"/> pixels; null when
    /// it is away from the outline.
    /// </summary>
    public static (HudEdge Edge, int Along)? EdgeUnder(PixelRect area, int x, int y, int reach = 10)
    {
        var inX = x >= area.X - reach && x <= area.Right + reach;
        var inY = y >= area.Y - reach && y <= area.Bottom + reach;
        if (!inX || !inY) return null;
        var top = Math.Abs(y - area.Y);
        var bottom = Math.Abs(y - area.Bottom);
        var left = Math.Abs(x - area.X);
        var right = Math.Abs(x - area.Right);
        var nearest = Math.Min(Math.Min(top, bottom), Math.Min(left, right));
        if (nearest > reach) return null;
        if (nearest == top) return (HudEdge.Top, x);
        if (nearest == bottom) return (HudEdge.Bottom, x);
        if (nearest == left) return (HudEdge.Left, y);
        return (HudEdge.Right, y);
    }

    /// <summary>The largest picture Windows' H.264 encoders take (level 5.1).</summary>
    public const int MaxEncodeWidth = 4096, MaxEncodeHeight = 2304;

    /// <summary>
    /// The video's size for a captured picture: the same, or scaled down to fit the encoder's limit keeping its
    /// shape (two side-by-side displays are wider than H.264 allows). Always even.
    /// </summary>
    public static (int Width, int Height) EncodeSize(int width, int height)
    {
        var scale = Math.Min(1.0, Math.Min(MaxEncodeWidth / (double)width, MaxEncodeHeight / (double)height));
        static int Even(double v) => Math.Max(2, (int)Math.Floor(v / 2) * 2);
        return (Even(width * scale), Even(height * scale));
    }

    /// <summary>The rectangle around all the given ones (all displays together).</summary>
    public static PixelRect Union(IEnumerable<PixelRect> rects)
    {
        int? l = null, t = null, r = null, b = null;
        foreach (var x in rects)
        {
            l = Math.Min(l ?? x.X, x.X);
            t = Math.Min(t ?? x.Y, x.Y);
            r = Math.Max(r ?? x.Right, x.Right);
            b = Math.Max(b ?? x.Bottom, x.Bottom);
        }
        return l is null ? default : new PixelRect(l.Value, t!.Value, r!.Value - l.Value, b!.Value - t.Value);
    }

    /// <summary>
    /// How to record an area that may cross displays: for each display it touches, the part of that display's
    /// picture to take (relative to the display) and where it goes in the video (relative to the area).
    /// </summary>
    public static List<(int Display, PixelRect Crop, int X, int Y)> SplitArea(PixelRect area, IReadOnlyList<PixelRect> displays)
    {
        var parts = new List<(int, PixelRect, int, int)>();
        for (var i = 0; i < displays.Count; i++)
        {
            var d = displays[i];
            var left = Math.Max(area.X, d.X);
            var top = Math.Max(area.Y, d.Y);
            var right = Math.Min(area.Right, d.Right);
            var bottom = Math.Min(area.Bottom, d.Bottom);
            if (right <= left || bottom <= top) continue;
            parts.Add((i, new PixelRect(left - d.X, top - d.Y, right - left, bottom - top), left - area.X, top - area.Y));
        }
        return parts;
    }

    /// <summary>The area moved by (dx, dy), same size, kept inside <paramref name="bounds"/> (all displays together).</summary>
    public static PixelRect Move(PixelRect area, int dx, int dy, PixelRect bounds) => area with
    {
        X = Math.Clamp(area.X + dx, bounds.X, Math.Max(bounds.X, bounds.Right - area.Width)),
        Y = Math.Clamp(area.Y + dy, bounds.Y, Math.Max(bounds.Y, bounds.Bottom - area.Height)),
    };

    /// <summary>The display wholly holding <paramref name="area"/>, or -1 when it crosses displays (or is off them all).</summary>
    public static int DisplayHolding(PixelRect area, IReadOnlyList<PixelRect> displays)
    {
        for (var i = 0; i < displays.Count; i++)
        {
            var d = displays[i];
            if (area.X >= d.X && area.Y >= d.Y && area.Right <= d.Right && area.Bottom <= d.Bottom) return i;
        }
        return -1;
    }

    /// <summary>Windows' name for a display: "\\.\DISPLAY2" → "Display 2".</summary>
    public static string DisplayName(string deviceName)
    {
        var digits = new string(deviceName.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        return digits.Length > 0 ? "Display " + digits : "Display";
    }

    /// <summary>Rounds a size down to even numbers (video encoders need them), at least 2.</summary>
    public static (int Width, int Height) EvenSize(int width, int height) => (Math.Max(2, width & ~1), Math.Max(2, height & ~1));

    /// <summary>
    /// Which window is under the mouse: the first, in front-to-back order, whose rectangle holds the point; -1 for none.
    /// </summary>
    public static int WindowAt(IReadOnlyList<PixelRect> frontToBack, int x, int y)
    {
        for (var i = 0; i < frontToBack.Count; i++)
        {
            var r = frontToBack[i];
            if (x >= r.X && x < r.Right && y >= r.Y && y < r.Bottom) return i;
        }
        return -1;
    }

    /// <summary>
    /// The part of a captured frame to copy onto the video picture, clipped so it never reads past the frame
    /// (a window that got smaller, a display that changed) or writes past the picture. Null when nothing is left.
    /// </summary>
    public static PixelRect? Clip(PixelRect crop, int frameWidth, int frameHeight, int roomWidth, int roomHeight)
    {
        var w = Math.Min(Math.Min(crop.Width, frameWidth - crop.X), roomWidth);
        var h = Math.Min(Math.Min(crop.Height, frameHeight - crop.Y), roomHeight);
        return w <= 0 || h <= 0 || crop.X < 0 || crop.Y < 0 ? null : new PixelRect(crop.X, crop.Y, w, h);
    }

    public static int ClampFps(int fps) => Math.Clamp(fps <= 0 ? 30 : fps, 5, 60);

    /// <summary>
    /// H.264 bitrate in bits per second: about 0.12 bits per pixel per frame, enough for crisp text,
    /// kept between 2 and 40 Mbit/s.
    /// </summary>
    public static uint Bitrate(int width, int height, int fps) =>
        (uint)Math.Clamp((long)width * height * ClampFps(fps) * 12 / 100, 2_000_000, 40_000_000);

    /// <summary>Whether a frame should be kept at <paramref name="fps"/>: drops frames that come too soon after the last kept one.</summary>
    public static bool KeepFrame(TimeSpan frameTime, TimeSpan? lastKept, int fps)
    {
        if (lastKept is null) return true;
        // A little early is fine, so 60 Hz screens still give a steady 30 fps.
        var gap = TimeSpan.FromSeconds(1.0 / ClampFps(fps)) * 0.9;
        return frameTime - lastKept.Value >= gap;
    }

    public static string FileName(DateTime now) => $"WinSpace {now:yyyy-MM-dd HH-mm-ss}.mp4";

    /// <summary>"0:07", "12:34", "1:02:03".</summary>
    public static string Elapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>"3.4 MB", "820 KB".</summary>
    public static string Size(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024):0.#} MB" : $"{Math.Max(1, bytes / 1024)} KB";
}
