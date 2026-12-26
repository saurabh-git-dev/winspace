using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class GitChangeTests
{
    private const string Repo = @"E:\Work\repo";

    [Theory]
    [InlineData(@"E:\Work\repo\src\app.ts", true)]            // you saved a file
    [InlineData(@"E:\Work\repo\.git\index", true)]            // staged / committed
    [InlineData(@"E:\Work\repo\.git\HEAD", true)]             // switched branch
    [InlineData(@"E:\Work\repo\.git\refs\heads\main", true)]  // new commit
    [InlineData(@"E:\Work\repo\.git\refs\remotes\origin\main", true)] // pushed / fetched
    [InlineData(@"E:\Work\repo\.git\objects\ab\cdef", false)] // git's own storage
    [InlineData(@"E:\Work\repo\.git\index.lock", false)]
    [InlineData(@"E:\Work\repo\.git\logs\HEAD", false)]
    [InlineData(@"E:\Work\repo\node_modules\x\y.js", false)]  // package installs
    [InlineData(@"E:\Work\repo\obj\Debug\a.dll", false)]      // build output
    [InlineData(@"E:\Work\other\file.txt", false)]            // not in this repo
    public void Which_changes_matter(string path, bool matters)
    {
        Assert.Equal(matters, GitChange.Matters(Repo, path));
    }

    [Fact]
    public void A_repo_inside_a_busy_looking_folder_still_counts()
    {
        const string repo = @"C:\Users\me\AppData\Local\proj";
        Assert.True(GitChange.Matters(repo, repo + @"\readme.md"));
        Assert.False(GitChange.Matters(repo, repo + @"\node_modules\a.js"));
    }
}
