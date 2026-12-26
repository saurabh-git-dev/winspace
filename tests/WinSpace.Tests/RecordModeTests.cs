using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class RecordModeTests
{
    [Fact]
    public void Sizes_within_the_encoder_limit_are_kept()
    {
        Assert.Equal((2560, 1440), RecordingMath.EncodeSize(2560, 1440));
        Assert.Equal((1280, 720), RecordingMath.EncodeSize(1280, 720));
    }

    [Fact]
    public void Two_side_by_side_displays_are_scaled_to_fit_keeping_their_shape()
    {
        var (w, h) = RecordingMath.EncodeSize(5120, 1440);
        Assert.Equal(4096, w);
        Assert.Equal(1152, h);
        var (w2, h2) = RecordingMath.EncodeSize(3840, 4320); // stacked 4K: height limits
        Assert.True(h2 <= RecordingMath.MaxEncodeHeight && w2 % 2 == 0 && h2 % 2 == 0);
        Assert.Equal(3840 / 4320.0, w2 / (double)h2, 2);
    }

    [Fact]
    public void Union_of_displays()
    {
        var u = RecordingMath.Union(new[] { new PixelRect(0, 0, 2560, 1440), new PixelRect(2560, -200, 1920, 1080) });
        Assert.Equal(new PixelRect(0, -200, 4480, 1640), u);
        Assert.Equal(default, RecordingMath.Union(Array.Empty<PixelRect>()));
    }

    [Fact]
    public void Even_sizes()
    {
        Assert.Equal((1280, 720), RecordingMath.EvenSize(1281, 721));
        Assert.Equal((2, 2), RecordingMath.EvenSize(1, 0));
    }

    [Fact]
    public void Window_under_the_mouse_is_the_frontmost_holding_it()
    {
        var windows = new[] { new PixelRect(100, 100, 200, 200), new PixelRect(0, 0, 1000, 800) };
        Assert.Equal(0, RecordingMath.WindowAt(windows, 150, 150));
        Assert.Equal(1, RecordingMath.WindowAt(windows, 50, 50));
        Assert.Equal(-1, RecordingMath.WindowAt(windows, 1500, 50));
        Assert.Equal(1, RecordingMath.WindowAt(windows, 300, 150)); // right edge is outside the first
    }

    [Fact]
    public void Last_area_comes_back_on_the_same_display()
    {
        var left = new PixelRect(0, 0, 2560, 1440);
        var right = new PixelRect(2560, 0, 2560, 1440);
        var saved = RecordArea.From(right, new PixelRect(100, 200, 1280, 720));
        Assert.Equal((right, new PixelRect(100, 200, 1280, 720)), saved.Resolve(new[] { left, right }));
    }

    [Fact]
    public void Last_area_is_kept_on_a_display_that_got_smaller_and_gone_when_the_display_is()
    {
        var saved = RecordArea.From(new PixelRect(2560, 0, 2560, 1440), new PixelRect(1800, 900, 1280, 720));
        var smaller = new PixelRect(2560, 0, 1920, 1080);
        var resolved = saved.Resolve(new[] { smaller })!.Value;
        Assert.Equal(smaller, resolved.Display);
        Assert.True(resolved.Area.Right <= 1920 && resolved.Area.Bottom <= 1080);
        Assert.Null(saved.Resolve(new[] { new PixelRect(0, 0, 2560, 1440) }));
    }

    [Fact]
    public void Last_area_across_both_displays_comes_back()
    {
        var left = new PixelRect(0, 0, 2560, 1440);
        var right = new PixelRect(2560, 0, 2560, 1440);
        var all = RecordingMath.Union(new[] { left, right });
        var saved = RecordArea.From(all, new PixelRect(2000, 100, 1200, 600));
        Assert.Equal((all, new PixelRect(2000, 100, 1200, 600)), saved.Resolve(new[] { left, right }));
        // A box on the left display is not mistaken for one across both (same top-left corner).
        var onLeft = RecordArea.From(left, new PixelRect(10, 10, 640, 480));
        Assert.Equal(left, onLeft.Resolve(new[] { left, right })!.Value.Display);
    }

    [Fact]
    public void An_area_across_two_displays_is_split_into_their_parts()
    {
        var displays = new[] { new PixelRect(0, 0, 2560, 1440), new PixelRect(2560, 0, 2560, 1440) };
        var parts = RecordingMath.SplitArea(new PixelRect(2000, 100, 1200, 600), displays);
        Assert.Equal(2, parts.Count);
        Assert.Equal((0, new PixelRect(2000, 100, 560, 600), 0, 0), parts[0]);
        Assert.Equal((1, new PixelRect(0, 100, 640, 600), 560, 0), parts[1]);
    }

    [Fact]
    public void Displays_at_different_heights_split_with_offsets()
    {
        var displays = new[] { new PixelRect(0, 0, 1920, 1080), new PixelRect(1920, 300, 1920, 1080) };
        var parts = RecordingMath.SplitArea(new PixelRect(1800, 200, 400, 400), displays);
        Assert.Equal((0, new PixelRect(1800, 200, 120, 400), 0, 0), parts[0]);
        Assert.Equal((1, new PixelRect(0, 0, 280, 300), 120, 100), parts[1]);
    }

    [Fact]
    public void Moving_an_area_keeps_its_size_and_stays_on_the_displays()
    {
        var all = new PixelRect(0, 0, 5120, 1440);
        var area = new PixelRect(1000, 300, 1280, 720);
        Assert.Equal(new PixelRect(1500, 250, 1280, 720), RecordingMath.Move(area, 500, -50, all));
        Assert.Equal(new PixelRect(5120 - 1280, 0, 1280, 720), RecordingMath.Move(area, 9000, -900, all));
        Assert.Equal(new PixelRect(0, 1440 - 720, 1280, 720), RecordingMath.Move(area, -9000, 9000, all));
    }

    [Fact]
    public void Which_display_holds_an_area()
    {
        var displays = new[] { new PixelRect(0, 0, 2560, 1440), new PixelRect(2560, 0, 2560, 1440) };
        Assert.Equal(1, RecordingMath.DisplayHolding(new PixelRect(2600, 10, 100, 100), displays));
        Assert.Equal(-1, RecordingMath.DisplayHolding(new PixelRect(2500, 10, 100, 100), displays));
    }

    [Theory]
    [InlineData(@"\\.\DISPLAY2", "Display 2")]
    [InlineData(@"\\.\DISPLAY12", "Display 12")]
    [InlineData("odd", "Display")]
    public void Display_names(string device, string expected) => Assert.Equal(expected, RecordingMath.DisplayName(device));

    [Fact]
    public void Last_area_survives_the_real_settings_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "winspace-lastarea-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var c = new AppConfig();
            c.Recording.LastArea = RecordArea.From(new PixelRect(0, 0, 5120, 1440), new PixelRect(1760, 320, 1600, 800));
            ConfigStore.Save(path, c);
            var back = ConfigStore.Load(path, () => throw new InvalidOperationException());
            Assert.Equal(1600, back.Recording.LastArea!.Width);
            Assert.Equal(5120, back.Recording.LastArea.DisplayWidth);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Last_area_is_saved_with_the_settings()
    {
        var c = new AppConfig();
        c.Recording.LastArea = RecordArea.From(new PixelRect(0, 0, 1920, 1080), new PixelRect(10, 20, 640, 480));
        var json = System.Text.Json.JsonSerializer.Serialize(c);
        var back = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json)!;
        Assert.Equal(640, back.Recording.LastArea!.Width);
        Assert.Equal(20, back.Recording.LastArea.Y);
    }

    [Fact]
    public void Clip_keeps_copies_inside_the_frame_and_the_picture()
    {
        // A window that shrank: copy only what the frame has.
        Assert.Equal(new PixelRect(0, 0, 800, 500), RecordingMath.Clip(new PixelRect(0, 0, 1000, 600), 800, 500, 1000, 600));
        // A window that grew: copy only what fits the picture.
        Assert.Equal(new PixelRect(0, 0, 1000, 600), RecordingMath.Clip(new PixelRect(0, 0, 1200, 900), 1200, 900, 1000, 600));
        // An area past the frame's edge.
        Assert.Equal(new PixelRect(100, 100, 50, 60), RecordingMath.Clip(new PixelRect(100, 100, 200, 200), 150, 160, 2000, 2000));
        Assert.Null(RecordingMath.Clip(new PixelRect(500, 0, 100, 100), 400, 400, 1000, 1000));
    }
}
