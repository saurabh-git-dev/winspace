using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class GitStatusTests
{
    [Fact]
    public void Nested_repos_and_worktrees_are_not_counted()
    {
        const string output = "## main...origin/main\n?? .claude/worktrees/oidc-hardening/\n?? notes/\n?? todo.txt\n";
        var s = GitStatus.Parse(output, path => path == ".claude/worktrees/oidc-hardening/");
        Assert.Equal(2, s.Untracked); // notes/ and todo.txt are real new work
        var clean = GitStatus.Parse("## main...origin/main\n?? .claude/worktrees/oidc-hardening/\n", _ => true);
        Assert.False(clean.NeedsAttention);
    }

    [Fact]
    public void Clean_repo_has_nothing()
    {
        var s = GitStatus.Parse("## main...origin/main\n");
        Assert.False(s.HasChanges);
        Assert.False(s.NeedsAttention);
        Assert.Equal("main", s.Branch);
        Assert.Equal("main: Nothing to commit", s.Describe());
    }

    [Fact]
    public void Counts_changed_and_new_files()
    {
        var s = GitStatus.Parse("## main\r\n M src/a.cs\r\nM  src/b.cs\r\n D old.txt\r\nR  x -> y\r\n?? new.txt\r\n?? notes/\r\n");
        Assert.Equal(4, s.Changed);
        Assert.Equal(2, s.Untracked);
        Assert.True(s.HasChanges);
        Assert.Equal("main: 4 changed files, 2 new files", s.Describe());
    }

    [Fact]
    public void Reads_ahead_and_behind()
    {
        var s = GitStatus.Parse("## dev...origin/dev [ahead 2, behind 1]\n");
        Assert.Equal("dev", s.Branch);
        Assert.Equal(2, s.Ahead);
        Assert.Equal(1, s.Behind);
        Assert.False(s.HasChanges);
        Assert.True(s.NeedsAttention); // unpushed commits are worth a mark too
        Assert.Equal("dev: 2 commits not pushed, 1 commit to pull", s.Describe());
    }

    [Fact]
    public void Only_behind_is_not_flagged()
    {
        var s = GitStatus.Parse("## main...origin/main [behind 3]\n");
        Assert.False(s.NeedsAttention);
    }

    [Fact]
    public void New_repo_without_commits()
    {
        var s = GitStatus.Parse("## No commits yet on main\n?? README.md\n");
        Assert.Equal("main", s.Branch);
        Assert.Equal(1, s.Untracked);
        Assert.Equal("main: 1 new file", s.Describe());
    }

    [Fact]
    public void Ignored_files_and_blank_lines_are_skipped()
    {
        var s = GitStatus.Parse("## main\n!! bin/\n\n");
        Assert.False(s.HasChanges);
    }

    [Fact]
    public void Finds_repos_by_git_folder_or_file()
    {
        var folder = Path.Combine("C:", "code", "app");
        var git = Path.Combine(folder, ".git");
        Assert.True(GitStatus.IsRepo(folder, p => p == git, _ => false));
        Assert.True(GitStatus.IsRepo(folder, _ => false, p => p == git)); // worktree
        Assert.False(GitStatus.IsRepo(folder, _ => false, _ => false));
        Assert.False(GitStatus.IsRepo("", _ => true, _ => true));
    }
}
