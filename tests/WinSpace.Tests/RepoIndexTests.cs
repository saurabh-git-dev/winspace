using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

/// <summary>The index marks folders that hold a .git, so search can offer "Open in VS Code".</summary>
public class RepoIndexTests
{
    private static readonly Dictionary<string, (string, bool)[]> Disk = new(StringComparer.OrdinalIgnoreCase)
    {
        [@"D:\"] = new[] { ("Code", true), ("Photos", true) },
        [@"D:\Code"] = new[] { ("shop-app", true), ("shop-app-wt", true), ("notes", true), ("Mixed.GIT", true) },
        [@"D:\Code\shop-app"] = new[] { (".git", true), ("src", true), ("README.md", false) },
        [@"D:\Code\shop-app\src"] = new[] { ("shop-lib", true) },
        [@"D:\Code\shop-app\src\shop-lib"] = new[] { (".git", false), ("lib.cs", false) },   // submodule: .git is a file
        [@"D:\Code\shop-app-wt"] = new[] { (".git", false), ("src", true) },                  // worktree: .git is a file
        [@"D:\Code\notes"] = new[] { ("shop-ideas.md", false), (".gitignore", false) },       // no .git: not a repo
        [@"D:\Code\Mixed.GIT"] = new[] { (".GIT", true) },                                    // Windows ignores case
        [@"D:\Photos"] = new[] { ("shop-front.jpg", false) },
    };

    private static IEnumerable<(string, bool)> List(string path) =>
        Disk.TryGetValue(path.TrimEnd('\\').Length == 2 ? path.TrimEnd('\\') + "\\" : path.TrimEnd('\\'), out var e) ? e : Array.Empty<(string, bool)>();

    private static FileIndex Build() => FileIndex.Build(new[] { @"D:\" }, List);

    private static Dictionary<string, bool> RepoFlags(FileIndex index, string query) =>
        index.Search(query).ToDictionary(f => f.Path, f => f.IsRepo, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Folders_with_a_git_folder_are_repos()
    {
        var flags = RepoFlags(Build(), "shop");
        Assert.True(flags[@"D:\Code\shop-app"]);
    }

    [Fact]
    public void A_git_file_counts_too_for_worktrees_and_submodules()
    {
        var flags = RepoFlags(Build(), "shop");
        Assert.True(flags[@"D:\Code\shop-app-wt"]);
        Assert.True(flags[@"D:\Code\shop-app\src\shop-lib"]);
    }

    [Fact]
    public void Plain_folders_and_files_are_not_repos()
    {
        var index = Build();
        Assert.False(RepoFlags(index, "notes")[@"D:\Code\notes"]);
        Assert.False(RepoFlags(index, "shop")[@"D:\Code\notes\shop-ideas.md"]);
        Assert.False(RepoFlags(index, "shop")[@"D:\Photos\shop-front.jpg"]);
        Assert.False(RepoFlags(index, "code")[@"D:\Code"]); // holds repos, isn't one
    }

    [Fact]
    public void A_gitignore_alone_does_not_make_a_repo()
    {
        Assert.False(RepoFlags(Build(), "notes")[@"D:\Code\notes"]);
    }

    [Fact]
    public void Git_in_any_case_counts()
    {
        Assert.True(RepoFlags(Build(), "mixed")[@"D:\Code\Mixed.GIT"]);
    }

    [Fact]
    public void The_git_folder_itself_is_never_listed()
    {
        Assert.DoesNotContain(Build().Search("git"), f => f.Name.Equals(".git", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Counts_repos()
    {
        Assert.Equal(4, Build().Repos);
    }

    [Fact]
    public void Repos_survive_save_and_load()
    {
        var file = Path.Combine(Path.GetTempPath(), $"winspace-repos-{Guid.NewGuid():N}.bin");
        try
        {
            Build().Save(file);
            var loaded = FileIndex.Load(file)!;
            Assert.Equal(4, loaded.Repos);
            var flags = RepoFlags(loaded, "shop");
            Assert.True(flags[@"D:\Code\shop-app"]);
            Assert.False(flags[@"D:\Photos\shop-front.jpg"]);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void An_index_saved_before_repos_were_tracked_is_rebuilt()
    {
        var file = Path.Combine(Path.GetTempPath(), $"winspace-repos-{Guid.NewGuid():N}.bin");
        try
        {
            using (var w = new BinaryWriter(File.Create(file)))
            {
                w.Write(1); // the old format
                w.Write(DateTime.UtcNow.Ticks);
                w.Write(0);
                w.Write("\n");
                w.Write(0);
            }
            Assert.Null(FileIndex.Load(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Wildcard_listings_carry_the_flag()
    {
        var found = Build().Search("shop*");
        Assert.Contains(found, f => f.Path == @"D:\Code\shop-app" && f.IsRepo);
    }
}
