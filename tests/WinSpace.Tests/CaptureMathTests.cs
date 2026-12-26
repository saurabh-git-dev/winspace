using WinSpace.Core;

namespace WinSpace.Tests;

public class CaptureMathTests
{
    private static readonly PixelRect Screen = new(0, 0, 1920, 1080);

    [Fact]
    public void Centres_box_on_cursor()
    {
        var r = CaptureMath.CenterOn(960, 540, 800, 450, Screen);
        Assert.Equal(new PixelRect(560, 315, 800, 450), r);
    }

    [Fact]
    public void Pushes_box_inside_screen_near_top_left_corner()
    {
        var r = CaptureMath.CenterOn(10, 10, 800, 450, Screen);
        Assert.Equal(0, r.X);
        Assert.Equal(0, r.Y);
        Assert.Equal(800, r.Width);
    }

    [Fact]
    public void Pushes_box_inside_screen_near_bottom_right_corner()
    {
        var r = CaptureMath.CenterOn(1915, 1075, 800, 450, Screen);
        Assert.Equal(1920, r.Right);
        Assert.Equal(1080, r.Bottom);
    }

    [Fact]
    public void Works_on_a_second_monitor_with_negative_origin()
    {
        var left = new PixelRect(-2560, 0, 2560, 1440);
        var r = CaptureMath.CenterOn(-2550, 700, 800, 450, left);
        Assert.Equal(-2560, r.X);
        Assert.True(r.Y >= 0 && r.Bottom <= 1440);
    }

    [Fact]
    public void Box_larger_than_screen_is_shrunk_to_screen()
    {
        var r = CaptureMath.CenterOn(960, 540, 5000, 5000, Screen);
        Assert.Equal(Screen, r);
    }

    [Fact]
    public void Resize_grows_and_shrinks_both_sides()
    {
        var (w, h) = CaptureMath.Resize(800, 450, 1);
        Assert.True(w > 800 && h > 450);
        (w, h) = CaptureMath.Resize(800, 450, -1);
        Assert.True(w < 800 && h < 450);
    }

    [Fact]
    public void Resize_width_only_keeps_height()
    {
        var (w, h) = CaptureMath.Resize(800, 450, 2, widthOnly: true);
        Assert.True(w > 800);
        Assert.Equal(450, h);
    }

    [Fact]
    public void Resize_height_only_keeps_width()
    {
        var (w, h) = CaptureMath.Resize(800, 450, -2, heightOnly: true);
        Assert.Equal(800, w);
        Assert.True(h < 450);
    }

    [Fact]
    public void Resize_never_goes_below_minimum()
    {
        var (w, h) = CaptureMath.Resize(50, 50, -30);
        Assert.Equal(CaptureMath.MinSize, w);
        Assert.Equal(CaptureMath.MinSize, h);
    }

    [Fact]
    public void Resize_always_grows_tiny_box()
    {
        var (w, h) = CaptureMath.Resize(CaptureMath.MinSize, CaptureMath.MinSize, 1);
        Assert.True(w > CaptureMath.MinSize && h > CaptureMath.MinSize);
    }

    [Fact]
    public void File_name_is_sortable_and_safe()
    {
        var name = CaptureMath.FileName(new DateTime(2026, 12, 26, 9, 5, 7));
        Assert.Equal("Screenshot 2026-12-26 090507.png", name);
        Assert.DoesNotContain(':', name);
    }
}
