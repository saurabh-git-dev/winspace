using WinSpace.Core;

namespace WinSpace.Tests;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "winspace-tests-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Missing_file_is_created_from_defaults()
    {
        var config = ConfigStore.Load(FilePath, () => DefaultConfig.Create(new[] { @"E:\proj\alpha" }));
        Assert.True(File.Exists(FilePath));
        Assert.Contains(config.Items, i => i.Kind == ItemKind.Project && i.Name == "alpha" && i.OnQuickBar);
        Assert.Equal(5, config.Clocks.Count);
    }

    [Fact]
    public void Round_trips_with_enum_names()
    {
        var original = DefaultConfig.Create(Array.Empty<string>());
        ConfigStore.Save(FilePath, original);
        var json = File.ReadAllText(FilePath);
        Assert.Contains("\"kind\": \"App\"", json);
        Assert.Contains("\"quickBar\": \"Alt+`\"", json); // readable, not \u002B
        Assert.DoesNotContain(": null", json);

        var loaded = ConfigStore.Load(FilePath, () => throw new InvalidOperationException("should not use defaults"));
        Assert.Equal(original.Items.Count, loaded.Items.Count);
        Assert.Equal("Docker Desktop", loaded.Items.Single(i => i.Name == "Docker").ProcessName);
    }

    [Fact]
    public void Accepts_comments_trailing_commas_and_fills_gaps()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """
        {
          // hand edited
          "hotkeys": { "quickBar": "" },
          "items": [ { "kind": "folder", "path": "C:\\Temp\\" }, ],
        }
        """);

        var config = ConfigStore.Load(FilePath, () => throw new InvalidOperationException());
        Assert.Equal("Alt+`", config.Hotkeys.QuickBar);
        Assert.Equal("Temp", config.Items.Single().Name);
        Assert.NotNull(config.Screenshot);
    }

    [Fact]
    public void Broken_file_is_backed_up_and_replaced()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");

        var config = ConfigStore.Load(FilePath, () => DefaultConfig.Create(Array.Empty<string>()));
        Assert.True(File.Exists(FilePath + ".bad"));
        Assert.Equal("{ not json", File.ReadAllText(FilePath + ".bad"));
        Assert.NotEmpty(config.Items);
    }

    [Fact]
    public void Normalize_drops_items_without_path_and_fixes_tiny_capture_size()
    {
        var config = new AppConfig
        {
            Items = { new LaunchItem { Name = "nothing", Path = " " }, new LaunchItem { Path = @"C:\apps\tool.exe", Kind = ItemKind.App } },
            Screenshot = new ScreenshotConfig { Width = 1, Height = 1 },
        }.Normalize();

        Assert.Single(config.Items);
        Assert.Equal("tool", config.Items[0].Name);
        Assert.Equal(800, config.Screenshot.Width);
    }

    [Fact]
    public void Defaults_put_requested_apps_on_quick_bar()
    {
        var config = DefaultConfig.Create(Array.Empty<string>());
        var quick = config.Items.Where(i => i.OnQuickBar).Select(i => i.Name).ToList();
        Assert.Contains("Docker", quick);
        Assert.Contains("Slack", quick);
        Assert.Contains("KeePassXC", quick);
        Assert.All(config.Clocks, c => Assert.True(ClockFormatter.IsKnown(c.TimeZoneId), c.TimeZoneId));
    }
}
