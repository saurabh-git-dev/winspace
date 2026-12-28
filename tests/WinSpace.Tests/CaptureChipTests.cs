using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class CaptureChipTests
{
    private static readonly PixelRect Work = new(0, 0, 1920, 1040);

    [Fact]
    public void Sits_top_centre_just_below_the_edge()
    {
        var chip = CaptureChip.Place(Work, 400, 90);
        Assert.Equal(new PixelRect(760, CaptureChip.Margin, 400, 90), chip);
    }

    [Fact]
    public void Follows_a_second_display_and_a_top_taskbar()
    {
        var work = new PixelRect(1920, 48, 2560, 1392);
        var chip = CaptureChip.Place(work, 400, 90);
        Assert.Equal(1920 + (2560 - 400) / 2, chip.X);
        Assert.Equal(48 + CaptureChip.Margin, chip.Y);
    }

    [Fact]
    public void Never_bigger_than_a_tiny_screen()
    {
        var chip = CaptureChip.Place(new PixelRect(0, 0, 300, 60), 400, 90);
        Assert.Equal(new PixelRect(0, 0, 300, 60), chip);
    }

    [Theory]
    [InlineData(1600, 900, 0, 0, 160, 90)]    // same shape: fills
    [InlineData(900, 900, 35, 0, 90, 90)]     // square: bars at the sides
    [InlineData(1600, 200, 0, 35, 160, 20)]   // very wide: bars top and bottom
    public void Fits_the_picture_whole(int w, int h, int x, int y, int fw, int fh)
    {
        var box = new PixelRect(0, 0, 160, 90);
        Assert.Equal(new PixelRect(x, y, fw, fh), CaptureChip.Fit(w, h, box));
    }

    [Fact]
    public void Fit_keeps_the_box_for_bad_sizes()
    {
        var box = new PixelRect(5, 5, 160, 90);
        Assert.Equal(box, CaptureChip.Fit(0, 100, box));
        Assert.Equal(box, CaptureChip.Fit(100, 0, box));
    }

    [Fact]
    public void Fit_never_vanishes()
    {
        var r = CaptureChip.Fit(10000, 1, new PixelRect(0, 0, 160, 90));
        Assert.True(r.Height >= 1);
    }

    [Fact]
    public void Starts_from_the_captured_area()
    {
        var shot = new PixelRect(300, 400, 800, 450);
        Assert.Equal(shot, CaptureChip.Start(shot, Work, 800, 450));
    }

    [Fact]
    public void Starts_in_the_middle_when_the_area_is_unknown_or_off_screen()
    {
        foreach (var captured in new PixelRect?[] { null, new PixelRect(0, 0, 0, 0), new PixelRect(5000, 5000, 100, 100) })
        {
            var start = CaptureChip.Start(captured, Work, 1600, 900);
            Assert.True(start.Width > 0 && start.Height > 0);
            Assert.InRange(start.X + start.Width / 2, 900, 1020);    // centred
            Assert.InRange(start.Y + start.Height / 2, 460, 580);
            Assert.InRange((double)start.Width / start.Height, 1.7, 1.85); // the image's shape
        }
    }

    [Fact]
    public void Around_holds_both()
    {
        var a = new PixelRect(100, 500, 50, 50);
        var b = new PixelRect(800, 12, 160, 90);
        Assert.Equal(new PixelRect(100, 12, 860, 538), CaptureChip.Around(a, b));
    }

    [Fact]
    public void The_flight_goes_from_the_capture_to_the_picture()
    {
        var from = new PixelRect(0, 600, 1000, 400);
        var to = new PixelRect(800, 20, 100, 40);
        Assert.Equal(from, CaptureChip.At(from, to, 0));
        Assert.Equal(to, CaptureChip.At(from, to, 1));
        Assert.Equal(new PixelRect(400, 310, 550, 220), CaptureChip.At(from, to, 0.5));
        Assert.Equal(to, CaptureChip.At(from, to, 3));     // clamped
        Assert.Equal(from, CaptureChip.At(from, to, -1));
    }

    [Fact]
    public void Ease_starts_slow_ends_slow_and_is_smooth()
    {
        Assert.Equal(0, CaptureChip.Ease(0), 6);
        Assert.Equal(1, CaptureChip.Ease(1), 6);
        Assert.Equal(0.5, CaptureChip.Ease(0.5), 6);
        Assert.True(CaptureChip.Ease(0.1) < 0.1);
        Assert.True(CaptureChip.Ease(0.9) > 0.9);
        var last = 0.0;
        for (var t = 0.0; t <= 1.0; t += 0.01)
        {
            var e = CaptureChip.Ease(t);
            Assert.True(e >= last - 1e-9);
            last = e;
        }
    }

    [Fact]
    public void Recordings_stay_a_little_longer()
    {
        Assert.True(CaptureChip.HideAfter(true) > CaptureChip.HideAfter(false));
        Assert.True(CaptureChip.AfterLeave < CaptureChip.HideAfter(false));
    }
}
