using WinSpace.Core;

namespace WinSpace.Tests;

public class TerminalGroupTests
{
    [Fact]
    public void Defaults_have_three_terminals_in_one_group_opening_new_windows()
    {
        var terminals = DefaultConfig.Create(Array.Empty<string>()).Items
            .Where(i => i.Group == DefaultConfig.TerminalsGroup).ToList();

        Assert.Equal(new[] { "Terminal", "PowerShell", "Git Bash" }, terminals.Select(t => t.Name));
        Assert.All(terminals, t =>
        {
            Assert.Equal(ItemKind.App, t.Kind);
            Assert.True(t.NewWindow);
            Assert.False(t.StartMinimized);
        });
    }

    [Fact]
    public void Group_and_new_window_survive_a_save_and_load()
    {
        var path = Path.Combine(Path.GetTempPath(), "winspace-group-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            ConfigStore.Save(path, DefaultConfig.Create(Array.Empty<string>()));
            var loaded = ConfigStore.Load(path, () => throw new InvalidOperationException());
            var bash = loaded.Items.Single(i => i.Name == "Git Bash");
            Assert.Equal("Terminals", bash.Group);
            Assert.True(bash.NewWindow);
            Assert.Equal("--cd-to-home", bash.Arguments);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Old_items_without_group_load_as_ungrouped()
    {
        var path = Path.Combine(Path.GetTempPath(), "winspace-nogroup-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "items": [ { "name": "Slack", "kind": "App", "path": "slack.exe" } ] }""");
            var item = ConfigStore.Load(path, () => throw new InvalidOperationException()).Items.Single();
            Assert.Null(item.Group);
            Assert.False(item.NewWindow);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Resolves_bare_exe_on_path()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Windows\System32\powershell.exe" };
        var dirs = new[] { "", @"C:\Nope", "\"C:\\Windows\\System32\"" };
        Assert.Equal(@"C:\Windows\System32\powershell.exe", LaunchPlanner.ResolveOnPath("powershell.exe", dirs, files.Contains));
        Assert.Null(LaunchPlanner.ResolveOnPath("missing.exe", dirs, files.Contains));
    }

    [Fact]
    public void Rooted_path_resolves_to_itself_only_if_it_exists()
    {
        Assert.Equal(@"C:\a\b.exe", LaunchPlanner.ResolveOnPath(@"C:\a\b.exe", Array.Empty<string>(), _ => true));
        Assert.Null(LaunchPlanner.ResolveOnPath(@"C:\a\b.exe", Array.Empty<string>(), _ => false));
    }

    [Fact]
    public void Real_path_finds_windows_powershell()
    {
        Assert.NotNull(LaunchPlanner.ResolveOnPath("powershell.exe", LaunchPlanner.PathDirectories(), File.Exists));
    }
}
