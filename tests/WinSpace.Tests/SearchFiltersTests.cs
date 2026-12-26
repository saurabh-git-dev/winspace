using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class SearchFiltersTests
{
    [Theory]
    [InlineData(@"C:\code\app\node_modules\x\index.js", true)]
    [InlineData(@"C:\Users\you\go\pkg\mod\github.com\a.go", true)]
    [InlineData(@"C:\Users\you\AppData\Local\thing.txt", true)]
    [InlineData(@"E:\code\app\obj", true)]
    [InlineData(@"C:\Users\you\Documents\report.docx", false)]
    [InlineData(@"D:\Clients\Portal", false)]
    public void Skips_noise_folders(string path, bool noise)
    {
        Assert.Equal(noise, SearchFilters.IsNoise(path));
    }

    [Fact]
    public void Builds_a_prefix_query_per_word()
    {
        var sql = SearchFilters.IndexQuery("rep q4", 50)!;
        Assert.Contains("TOP 50", sql);
        Assert.Contains("CONTAINS(System.FileName, '\"rep*\" AND \"q4*\"')", sql);
    }

    [Fact]
    public void Searches_only_the_given_folders()
    {
        var sql = SearchFilters.IndexQuery("rep", 10, new[] { @"C:\Users\me\Documents", @"E:\Code\", @"E:\Code\app", @"C:\it's" })!;
        Assert.Contains(@"(SCOPE='file:C:\Users\me\Documents' OR SCOPE='file:E:\Code')", sql);
        Assert.DoesNotContain(@"E:\Code\app", sql); // covered by E:\Code
        Assert.DoesNotContain("it's", sql);         // a quote would break the query: skipped
    }

    [Fact]
    public void No_folders_means_everywhere()
    {
        Assert.Equal("SCOPE='file:'", SearchFilters.Scope(null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("'\"*")]
    public void Nothing_worth_asking_gives_no_query(string? query)
    {
        Assert.Null(SearchFilters.IndexQuery(query, 10));
    }

    [Fact]
    public void Quotes_and_wildcards_are_stripped()
    {
        var sql = SearchFilters.IndexQuery("it's \"x\" ab*cd", 10)!;
        Assert.DoesNotContain("it's", sql);
        Assert.Contains("\"its*\"", sql);
        Assert.Contains("\"ab*\" AND \"cd*\"", sql); // a wildcard splits the word
    }
}
