using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

/// <summary>The screenshot box moves over all displays together, so it can sit on either one or across the join.</summary>
public class CaptureAcrossDisplaysTests
{
    // A 2560×1440 display with a 1920×1080 one to its left (Windows puts the left one at negative X).
    private static readonly PixelRect Left = new(-1920, 0, 1920, 1080);
    private static readonly PixelRect Main = new(0, 0, 2560, 1440);
    private static readonly PixelRect All = RecordingMath.Union(new[] { Left, Main });
    private static readonly PixelRect Layer = new(0, 0, All.Width, All.Height); // the overlay's own coordinates

    [Fact]
    public void All_displays_make_one_layer()
    {
        Assert.Equal(new PixelRect(-1920, 0, 4480, 1440), All);
    }

    [Fact]
    public void The_box_can_sit_across_the_join()
    {
        // Cursor right on the join (screen X 0 = layer X 1920).
        var box = CaptureMath.CenterOn(1920, 500, 800, 450, Layer);
        Assert.Equal(new PixelRect(1520, 275, 800, 450), box);
        Assert.True(box.X + All.X < 0 && box.X + box.Width + All.X > 0); // part on each display
    }

    [Fact]
    public void The_box_moves_onto_the_other_display()
    {
        var onLeft = CaptureMath.CenterOn(960, 540, 800, 450, Layer);
        Assert.True(onLeft.X + onLeft.Width + All.X <= 0); // wholly on the left display
        var onMain = CaptureMath.CenterOn(1920 + 1280, 720, 800, 450, Layer);
        Assert.True(onMain.X + All.X >= 0); // wholly on the main one
    }

    [Fact]
    public void The_box_stops_at_the_outer_edges()
    {
        Assert.Equal(0, CaptureMath.CenterOn(10, 10, 800, 450, Layer).X);
        var right = CaptureMath.CenterOn(All.Width - 5, 10, 800, 450, Layer);
        Assert.Equal(All.Width, right.X + right.Width);
    }

    [Fact]
    public void A_box_wider_than_one_display_fits_on_both()
    {
        var box = CaptureMath.CenterOn(1920, 500, 3000, 400, Layer);
        Assert.Equal(3000, box.Width);
        Assert.InRange(box.X, 0, All.Width - 3000);
    }
}
