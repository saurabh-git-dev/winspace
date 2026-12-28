using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

/// <summary>The docs pictures are rendered from DemoConfig: it must hold only made-up, generic data.</summary>
public class DemoConfigTests
{
    [Fact]
    public void Has_projects_folders_links_apps_and_named_clocks()
    {
        var c = DemoConfig.Create();
        Assert.Contains(c.Items, i => Projects.Effective(i, DemoConfig.IsRepo) == ItemKind.Project);
        Assert.Contains(c.Items, i => i.Kind == ItemKind.Folder);
        Assert.Contains(c.Items, i => i.Kind == ItemKind.Url);
        Assert.Contains(c.Items, i => i.Kind == ItemKind.App);
        Assert.DoesNotContain(c.Clocks, k => k.TimeZoneId == "Local"); // the PC's own time zone stays out of pictures
    }

    [Fact]
    public void Uses_no_real_user_folders()
    {
        var c = DemoConfig.Create();
        var paths = c.Items.Select(i => i.Path)
            .Concat(DemoConfig.SearchRecent().Select(r => r.Path));
        foreach (var p in paths)
        {
            Assert.DoesNotContain(@"\Users\" + Environment.UserName + @"\", p, StringComparison.OrdinalIgnoreCase);
            if (p.Contains(@"\Users\", StringComparison.OrdinalIgnoreCase)) Assert.StartsWith(DemoConfig.Home + @"\", p);
            Assert.DoesNotContain("%USERPROFILE%", p, StringComparison.OrdinalIgnoreCase); // would expand to the real user folder
        }
        Assert.All(c.Items.Where(i => i.Kind == ItemKind.Url), i => Assert.StartsWith("https://example.com/", i.Path));
    }

    [Fact]
    public void Demo_projects_have_a_mix_of_git_states()
    {
        var projects = DemoConfig.Create().Items.Where(i => Projects.Effective(i, DemoConfig.IsRepo) == ItemKind.Project).Select(i => DemoConfig.Git(i.Name)).ToList();
        Assert.Contains(projects, g => g is { HasChanges: true });
        Assert.Contains(projects, g => g is { NeedsAttention: false });
        Assert.Contains(projects, g => g is null); // not a repo
    }
}
