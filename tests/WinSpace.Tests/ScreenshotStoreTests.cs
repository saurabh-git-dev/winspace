using WinSpace.Core;

namespace WinSpace.Tests;

public sealed class ScreenshotStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "winspace-shots-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    public ScreenshotStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Shot(string name, DateTime writtenUtc)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, new byte[] { 1 });
        File.SetLastWriteTimeUtc(path, writtenUtc);
        return path;
    }

    [Fact]
    public void Deletes_only_pngs_older_than_the_limit()
    {
        var old = Shot("old.png", Now.AddDays(-8));
        var edge = Shot("edge.png", Now.AddDays(-7).AddMinutes(1));
        var fresh = Shot("fresh.png", Now.AddHours(-1));
        var notes = Path.Combine(_dir, "notes.txt");
        File.WriteAllText(notes, "keep");
        File.SetLastWriteTimeUtc(notes, Now.AddDays(-30));

        Assert.Equal(1, ScreenshotStore.DeleteOlderThan(_dir, 7, Now));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(edge));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(notes));
    }

    [Fact]
    public void Zero_days_keeps_everything()
    {
        var old = Shot("old.png", Now.AddDays(-100));
        Assert.Equal(0, ScreenshotStore.DeleteOlderThan(_dir, 0, Now));
        Assert.True(File.Exists(old));
    }

    [Fact]
    public void Missing_folder_is_fine()
    {
        Assert.Equal(0, ScreenshotStore.DeleteOlderThan(Path.Combine(_dir, "nope"), 7, Now));
        Assert.Null(ScreenshotStore.Latest(Path.Combine(_dir, "nope")));
    }

    [Fact]
    public void Latest_is_the_newest_png()
    {
        Shot("a.png", Now.AddHours(-3));
        var newest = Shot("b.png", Now.AddMinutes(-1));
        Shot("c.png", Now.AddHours(-2));
        Assert.Equal(newest, ScreenshotStore.Latest(_dir));
    }

    [Fact]
    public void Old_default_folder_moves_to_the_temporary_folder()
    {
        var config = new AppConfig { Screenshot = new ScreenshotConfig { SaveFolder = ScreenshotStore.OldDefaultFolder, KeepDays = -3 } }.Normalize();
        Assert.Equal(ScreenshotStore.DefaultFolder, config.Screenshot.SaveFolder);
        Assert.Equal(0, config.Screenshot.KeepDays);

        var custom = new AppConfig { Screenshot = new ScreenshotConfig { SaveFolder = @"D:\Shots" } }.Normalize();
        Assert.Equal(@"D:\Shots", custom.Screenshot.SaveFolder);
        Assert.Equal(7, custom.Screenshot.KeepDays);
    }

    [Theory]
    [InlineData(10, 20, 110, 70, 10, 20, 100, 50)]   // normal drag
    [InlineData(110, 70, 10, 20, 10, 20, 100, 50)]   // dragged up-left
    [InlineData(-50, -50, 30.4, 30.6, 0, 0, 31, 31)] // starts outside, rounds outwards
    [InlineData(150, 80, 900, 900, 150, 80, 50, 20)] // ends outside
    public void Rect_from_drag(double x1, double y1, double x2, double y2, int x, int y, int w, int h)
    {
        Assert.Equal(new PixelRect(x, y, w, h), RectMath.FromDrag(x1, y1, x2, y2, 200, 100));
    }
}
