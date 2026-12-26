namespace WinSpace.Core;

/// <summary>Where the quick bar opens.</summary>
public enum QuickBarSpot
{
    /// <summary>Near the mouse, or where you dragged it (when pinned). The original behaviour.</summary>
    Free,
    Center,
    TopCenter,
    BottomCenter,
}

/// <summary>Look and size of the quick bar and panel.</summary>
public sealed class AppearanceConfig
{
    public QuickBarSpot QuickBarSpot { get; set; } = QuickBarSpot.Free;

    /// <summary>The drag handle on the left of the quick bar.</summary>
    public bool QuickBarDraggable { get; set; } = true;

    /// <summary>Quick bar size, percent of normal.</summary>
    public int QuickBarScale { get; set; } = 100;

    /// <summary>Most the search menu grows to, in DIPs (it scrolls beyond).</summary>
    public int MenuHeight { get; set; } = (int)MenuPlacement.Preferred;

    /// <summary>Panel width in DIPs.</summary>
    public int PanelWidth { get; set; } = 640;

    /// <summary>Panel size, percent of normal (text and icons).</summary>
    public int PanelScale { get; set; } = 100;

    /// <summary>Background opacity of the bar and panel, percent.</summary>
    public int Opacity { get; set; } = 100;

    /// <summary>Rounded corners of the bar and panel, in DIPs.</summary>
    public int CornerRadius { get; set; } = 16;

    public const int MinScale = 75, MaxScale = 150;
    public const int MinMenuHeight = 160, MaxMenuHeight = 800;
    public const int MinPanelWidth = 420, MaxPanelWidth = 1200;
    public const int MinOpacity = 60, MaxOpacity = 100;
    public const int MaxCorner = 24;

    /// <summary>Keeps hand-edited values in range.</summary>
    public AppearanceConfig Normalize()
    {
        if (!Enum.IsDefined(QuickBarSpot)) QuickBarSpot = QuickBarSpot.Free;
        QuickBarScale = Math.Clamp(QuickBarScale == 0 ? 100 : QuickBarScale, MinScale, MaxScale);
        PanelScale = Math.Clamp(PanelScale == 0 ? 100 : PanelScale, MinScale, MaxScale);
        MenuHeight = Math.Clamp(MenuHeight == 0 ? (int)MenuPlacement.Preferred : MenuHeight, MinMenuHeight, MaxMenuHeight);
        PanelWidth = Math.Clamp(PanelWidth == 0 ? 640 : PanelWidth, MinPanelWidth, MaxPanelWidth);
        Opacity = Math.Clamp(Opacity == 0 ? 100 : Opacity, MinOpacity, MaxOpacity);
        CornerRadius = Math.Clamp(CornerRadius, 0, MaxCorner);
        return this;
    }
}

public static class QuickBarPlacement
{
    /// <summary>Gap from the screen edge for the top and bottom spots, in pixels.</summary>
    public const int EdgeGap = 24;

    /// <summary>
    /// Top-left for the quick bar (w × h) on the work area of the display under the mouse.
    /// Free: just above the mouse (below it when there's no room), or <paramref name="saved"/> when given.
    /// </summary>
    public static (int X, int Y) Place(QuickBarSpot spot, PixelRect work, int cursorX, int cursorY, int w, int h, (int X, int Y)? saved = null)
    {
        int x, y;
        switch (spot)
        {
            case QuickBarSpot.Center:
                (x, y) = (work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2);
                break;
            case QuickBarSpot.TopCenter:
                (x, y) = (work.X + (work.Width - w) / 2, work.Y + EdgeGap);
                break;
            case QuickBarSpot.BottomCenter:
                (x, y) = (work.X + (work.Width - w) / 2, work.Bottom - h - EdgeGap);
                break;
            default:
                if (saved is { } s) return s;
                x = cursorX - w / 2;
                y = cursorY - h - 4;
                if (y < work.Y) y = cursorY + 12;
                break;
        }
        x = Math.Clamp(x, work.X, Math.Max(work.X, work.Right - w));
        y = Math.Clamp(y, work.Y, Math.Max(work.Y, work.Bottom - h));
        return (x, y);
    }
}
