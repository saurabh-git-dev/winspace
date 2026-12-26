using WinSpace.Core;

namespace WinSpace.Tests;

public class QuickMenuTests
{
    private static readonly (string Name, string Path)[] Items =
    {
        ("winspace", @"D:\Code\winspace"),
        ("api-server", @"E:\Work\api-server"),
        ("Web shop", @"E:\Work\shop-web"),
        ("Downloads", @"C:\Users\you\Downloads"),
        ("Server notes", @"E:\Notes\ops"),
        ("Clients", @"D:\Clients"),
    };

    private static string[] Run(string? query) =>
        QuickMenu.Filter(Items, i => i.Name, i => i.Path, query).Select(i => i.Name).ToArray();

    [Fact]
    public void Empty_query_keeps_everything_in_order()
    {
        Assert.Equal(Items.Select(i => i.Name), Run(""));
        Assert.Equal(Items.Select(i => i.Name), Run("   "));
        Assert.Equal(Items.Select(i => i.Name), Run(null));
    }

    [Fact]
    public void Name_start_beats_word_start()
    {
        var result = Run("server");
        Assert.Equal("Server notes", result[0]);
        Assert.Equal("api-server", result[1]);
    }

    [Fact]
    public void Letters_in_order_with_gaps_match()
    {
        Assert.Equal("winspace", Run("wnsp")[0]);
        Assert.Equal("Clients", Run("clnts")[0]);
        Assert.Equal("Downloads", Run("dwnld")[0]);
        Assert.Contains("Clients", Run("cs"));
    }

    [Fact]
    public void Exact_matches_rank_above_scattered_letters()
    {
        Assert.Equal("Web shop", Run("web")[0]);
    }

    [Fact]
    public void Name_matches_rank_above_path_matches()
    {
        Assert.Equal(new[] { "api-server", "Web shop" }, Run("work").Take(2));
        Assert.Equal("Web shop", Run("shop")[0]);
    }

    [Fact]
    public void Every_word_must_match_somewhere()
    {
        Assert.Equal("Web shop", Run("web work")[0]);
        Assert.Empty(Run("web xyz"));
        Assert.Empty(Run("qqq"));
    }
}
