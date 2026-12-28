using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

/// <summary>Saved folders become code projects by themselves: a git repository, or the folder's Code switch.</summary>
public class ProjectsTests
{
    private static readonly HashSet<string> Dirs = new(StringComparer.OrdinalIgnoreCase) { @"D:\code\shop\.git" };
    private static readonly HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase) { @"D:\code\shop-wt\.git" };

    private static bool IsRepo(string path) => Projects.IsRepo(path, Dirs.Contains, Files.Contains);

    [Theory]
    [InlineData(@"D:\code\shop", true)]       // .git folder
    [InlineData(@"D:\code\shop\", true)]      // trailing slash
    [InlineData(@"d:\CODE\SHOP", true)]       // any case
    [InlineData(@"D:\code\shop-wt", true)]    // .git file: a worktree
    [InlineData(@"D:\code\notes", false)]
    [InlineData(@"D:\code", false)]           // holds a repo, isn't one
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void Spots_git_repositories(string path, bool repo) => Assert.Equal(repo, IsRepo(path));

    [Fact]
    public void Bad_paths_are_not_repos()
    {
        Assert.False(Projects.IsRepo("C:\\bad\0path", Directory.Exists, File.Exists));
        Assert.False(Projects.IsRepo("Q:\\no\\such\\drive", Directory.Exists, File.Exists));
    }

    [Fact]
    public void Environment_variables_are_expanded()
    {
        var home = Environment.GetEnvironmentVariable("USERPROFILE") ?? @"C:\Users\x";
        Assert.True(Projects.IsRepo(@"%USERPROFILE%\repo", p => p.Equals(Path.Combine(home, "repo", ".git"), StringComparison.OrdinalIgnoreCase), _ => false));
    }

    [Fact]
    public void A_folder_that_is_a_repo_acts_as_a_project()
    {
        var item = new LaunchItem { Kind = ItemKind.Folder, Path = @"D:\code\shop" };
        Assert.Equal(ItemKind.Project, Projects.Effective(item, IsRepo));
    }

    [Fact]
    public void A_plain_folder_stays_a_folder()
    {
        var item = new LaunchItem { Kind = ItemKind.Folder, Path = @"D:\code\notes" };
        Assert.Equal(ItemKind.Folder, Projects.Effective(item, IsRepo));
    }

    [Fact]
    public void The_code_switch_makes_any_folder_a_project()
    {
        var item = new LaunchItem { Kind = ItemKind.Folder, Path = @"D:\code\notes", Code = true };
        Assert.Equal(ItemKind.Project, Projects.Effective(item, IsRepo));
    }

    [Theory]
    [InlineData(ItemKind.App)]
    [InlineData(ItemKind.Url)]
    public void Apps_and_links_never_become_projects(ItemKind kind)
    {
        var item = new LaunchItem { Kind = kind, Path = @"D:\code\shop", Code = true };
        Assert.Equal(kind, Projects.Effective(item, _ => true));
    }

    [Fact]
    public void Old_projects_become_folders_keeping_how_they_open()
    {
        var repo = Path.Combine(Path.GetTempPath(), $"winspace-proj-{Guid.NewGuid():N}");
        var plain = repo + "-plain";
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        Directory.CreateDirectory(plain);
        try
        {
            var c = new AppConfig
            {
                Items =
                {
                    new LaunchItem { Name = "repo", Kind = ItemKind.Project, Path = repo },
                    new LaunchItem { Name = "plain", Kind = ItemKind.Project, Path = plain },
                    new LaunchItem { Name = "docs", Kind = ItemKind.Folder, Path = plain },
                },
            }.Normalize();

            Assert.All(c.Items, i => Assert.Equal(ItemKind.Folder, i.Kind));
            Assert.False(c.Items[0].Code); // a repository opens as code anyway
            Assert.True(c.Items[1].Code);  // not a repository: the switch keeps it opening as code
            Assert.False(c.Items[2].Code); // a plain folder stays plain
            Assert.All(c.Items.Take(2), i => Assert.Equal(ItemKind.Project, Projects.Effective(i, p => Projects.IsRepo(p, Directory.Exists, File.Exists))));
        }
        finally
        {
            Directory.Delete(repo, true);
            Directory.Delete(plain, true);
        }
    }

    [Fact]
    public void The_code_switch_survives_saving()
    {
        var file = Path.Combine(Path.GetTempPath(), $"winspace-code-{Guid.NewGuid():N}.json");
        try
        {
            ConfigStore.Save(file, new AppConfig { Items = { new LaunchItem { Name = "n", Kind = ItemKind.Folder, Path = @"Q:\nowhere", Code = true } } });
            var loaded = ConfigStore.Load(file, () => new AppConfig());
            Assert.True(loaded.Items.Single().Code);
            Assert.Equal(ItemKind.Folder, loaded.Items.Single().Kind);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Demo_repos_are_the_made_up_code_folders()
    {
        Assert.True(DemoConfig.IsRepo(@"C:\code\acme-web"));
        Assert.False(DemoConfig.IsRepo(@"C:\code"));
        Assert.False(DemoConfig.IsRepo(@"C:\code\acme-web\src"));
        Assert.False(DemoConfig.IsRepo(@"C:\Users\you\Downloads"));
    }
}
