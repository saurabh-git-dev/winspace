using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class RecordingTests
{
    [Theory]
    [InlineData(10, 10, 14, 15, true)]
    [InlineData(10, 10, 10, 10, true)]
    [InlineData(10, 10, 30, 12, false)]
    [InlineData(10, 10, 12, 40, false)]
    public void Short_drags_are_clicks(double x1, double y1, double x2, double y2, bool click) =>
        Assert.Equal(click, RecordingMath.IsClick(x1, y1, x2, y2));

    [Fact]
    public void Area_gets_even_sizes()
    {
        var r = RecordingMath.Fit(new PixelRect(101, 51, 301, 201), 1920, 1080);
        Assert.Equal(0, r.Width % 2);
        Assert.Equal(0, r.Height % 2);
        Assert.Equal(300, r.Width);
        Assert.Equal(200, r.Height);
        Assert.Equal(101, r.X);
    }

    [Fact]
    public void Tiny_area_grows_around_its_centre()
    {
        var r = RecordingMath.Fit(new PixelRect(500, 500, 20, 10), 1920, 1080);
        Assert.Equal(RecordingMath.MinSize, r.Width);
        Assert.Equal(RecordingMath.MinSize, r.Height);
        Assert.Equal(478, r.X); // 500 - (64 - 20) / 2
        Assert.Equal(473, r.Y);
    }

    [Fact]
    public void Area_stays_on_the_display()
    {
        var r = RecordingMath.Fit(new PixelRect(1900, 1070, 20, 10), 1920, 1080);
        Assert.True(r.X + r.Width <= 1920);
        Assert.True(r.Y + r.Height <= 1080);
        Assert.True(r.X >= 0 && r.Y >= 0);
    }

    [Fact]
    public void Whole_display_is_trimmed_to_even()
    {
        Assert.Equal(new PixelRect(0, 0, 1366, 768), RecordingMath.Whole(1367, 769));
        Assert.Equal(new PixelRect(0, 0, 2560, 1440), RecordingMath.Whole(2560, 1440));
    }

    [Fact]
    public void Pill_goes_above_below_or_inside_the_area()
    {
        var screen = new PixelRect(0, 0, 1920, 1080);
        Assert.Equal((860, 392), RecordingMath.HudPosition(new PixelRect(660, 440, 600, 300), screen, 200, 40));
        Assert.Equal((860, 318), RecordingMath.HudPosition(new PixelRect(660, 10, 600, 300), screen, 200, 40)); // below
        Assert.Equal((860, 8), RecordingMath.HudPosition(RecordingMath.Whole(1920, 1080), screen, 200, 40)); // inside
        Assert.Equal((0, 392), RecordingMath.HudPosition(new PixelRect(0, 440, 100, 300), screen, 200, 40)); // kept on screen
        var right = new PixelRect(1920, 0, 2560, 1440); // a second display to the right
        Assert.Equal((4040, 492), RecordingMath.HudPosition(new PixelRect(3000, 540, 2280, 300), right, 200, 40));
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(1, 5)]
    [InlineData(30, 30)]
    [InlineData(144, 60)]
    public void Fps_is_kept_sensible(int given, int expected) => Assert.Equal(expected, RecordingMath.ClampFps(given));

    [Fact]
    public void Bitrate_scales_and_is_capped()
    {
        Assert.Equal(2_000_000u, RecordingMath.Bitrate(64, 64, 30));
        var hd = RecordingMath.Bitrate(1920, 1080, 30);
        Assert.InRange(hd, 5_000_000u, 10_000_000u);
        Assert.Equal(40_000_000u, RecordingMath.Bitrate(7680, 4320, 60));
    }

    [Fact]
    public void Frames_are_thinned_to_the_frame_rate()
    {
        var ms = (double v) => TimeSpan.FromMilliseconds(v);
        Assert.True(RecordingMath.KeepFrame(ms(0), null, 30));
        Assert.False(RecordingMath.KeepFrame(ms(16.7), ms(0), 30)); // 60 Hz screen: every other frame
        Assert.True(RecordingMath.KeepFrame(ms(33.3), ms(0), 30));
        Assert.True(RecordingMath.KeepFrame(ms(31), ms(0), 30)); // a little early is fine
        Assert.True(RecordingMath.KeepFrame(ms(16.7), ms(0), 60));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(7, "0:07")]
    [InlineData(754, "12:34")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-5, "0:00")]
    public void Elapsed_time_reads_like_a_stopwatch(int seconds, string expected) =>
        Assert.Equal(expected, RecordingMath.Elapsed(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(500, "1 KB")]
    [InlineData(820 * 1024, "820 KB")]
    [InlineData(3_565_158, "3.4 MB")]
    public void Sizes_read_nicely(long bytes, string expected) => Assert.Equal(expected, RecordingMath.Size(bytes));

    [Fact]
    public void File_name_is_dated_mp4() =>
        Assert.Equal("WinSpace 2026-12-26 18-40-05.mp4", RecordingMath.FileName(new DateTime(2026, 12, 26, 18, 40, 5)));

    [Fact]
    public void Settings_fill_in_recording_defaults()
    {
        var c = new AppConfig { Recording = null!, Hotkeys = new HotkeyConfig { Record = "" } }.Normalize();
        Assert.Equal("Ctrl+Alt+X", c.Hotkeys.Record);
        Assert.Equal(30, c.Recording.Fps);
        Assert.Equal(RecordingMath.DefaultFolder, c.Recording.SaveFolder);
        Assert.True(c.Recording.CopyToClipboard);
    }

    [Fact]
    public void Old_default_keys_move_to_z_for_screenshots_and_x_for_recording()
    {
        var c = new AppConfig { Hotkeys = new HotkeyConfig { Screenshot = "Ctrl+Alt+Z, Ctrl+Alt+X", Record = "Ctrl+Alt+R" } }.Normalize();
        Assert.Equal("Ctrl+Alt+Z", c.Hotkeys.Screenshot);
        Assert.Equal("Ctrl+Alt+X", c.Hotkeys.Record);
    }

    [Fact]
    public void Keys_you_chose_yourself_are_kept()
    {
        var c = new AppConfig { Hotkeys = new HotkeyConfig { Screenshot = "Ctrl+Alt+Q, Ctrl+Alt+X", Record = "Ctrl+Alt+R" } }.Normalize();
        Assert.Equal("Ctrl+Alt+Q, Ctrl+Alt+X", c.Hotkeys.Screenshot);
        Assert.Equal("Ctrl+Alt+R", c.Hotkeys.Record); // X is still a screenshot key here, so recording keeps R
    }

    [Fact]
    public void Old_recordings_are_cleaned_but_screenshots_are_left()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ws-rec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var oldMp4 = Path.Combine(dir, "a.mp4");
            var newMp4 = Path.Combine(dir, "b.mp4");
            var oldPng = Path.Combine(dir, "c.png");
            foreach (var f in new[] { oldMp4, newMp4, oldPng }) File.WriteAllText(f, "x");
            var now = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(oldMp4, now.AddDays(-9));
            File.SetLastWriteTimeUtc(oldPng, now.AddDays(-9));
            Assert.Equal(1, ScreenshotStore.DeleteOlderThan(dir, 7, now, "*.mp4"));
            Assert.True(File.Exists(oldPng));
            Assert.Equal(newMp4, ScreenshotStore.Latest(dir, "*.mp4"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
