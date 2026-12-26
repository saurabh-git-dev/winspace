using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class WildcardTests
{
    [Theory]
    [InlineData("*.pdf", "report.pdf", true)]
    [InlineData("*.pdf", "REPORT.PDF", true)]
    [InlineData("*.pdf", "report.pdf.bak", false)]   // an extension pattern must end the name
    [InlineData("*.pdf", "pdfs", false)]
    [InlineData("report*2024", "old_report_q1_2024.xlsx", true)]
    [InlineData("report*2024", "2024 report.xlsx", false)]
    [InlineData("q?.pdf", "q1.pdf", true)]
    [InlineData("q?.pdf", "q10.pdf", false)]
    [InlineData("rep* *.xlsx", "report 2024.xlsx", true)]   // every word must match
    [InlineData("rep* *.xlsx", "report 2024.pdf", false)]
    public void Matches(string query, string name, bool expected)
    {
        Assert.Equal(expected, Wildcard.Matcher(query)!(name));
    }

    [Fact]
    public void No_wildcards_means_normal_search()
    {
        Assert.Null(Wildcard.Matcher("report"));
        Assert.Null(Wildcard.Matcher("*"));
    }

    [Fact]
    public void Longest_plain_piece_is_used_to_find_candidates()
    {
        Assert.Equal("report", Wildcard.LongestLiteral("report*2024"));
        Assert.Equal(".pdf", Wildcard.LongestLiteral("*.pdf"));
    }

    [Fact]
    public void Ranker_keeps_only_names_that_fit()
    {
        var items = new[]
        {
            new SearchItem(SearchKind.File, "report.pdf", @"C:\a\report.pdf", SearchSource.Index),
            new SearchItem(SearchKind.File, "report.docx", @"C:\a\report.docx", SearchSource.Index),
            new SearchItem(SearchKind.Folder, "pdf", @"C:\a\pdf", SearchSource.Index),
        };
        var ranked = SearchRanker.Rank(items, "*.pdf", new SearchHistory(), DateTime.UtcNow);
        Assert.Equal(new[] { "report.pdf" }, ranked.Select(r => r.Item.Name));
    }

    [Fact]
    public void Windows_index_query_splits_on_wildcards()
    {
        var sql = SearchFilters.IndexQuery("report*2024", 10)!;
        Assert.Contains("'\"report*\" AND \"2024*\"'", sql);
        Assert.Contains("'\"pdf*\"'", SearchFilters.IndexQuery("*.pdf", 10)!);
    }
}
