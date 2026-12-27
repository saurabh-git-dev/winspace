using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class TypoTests
{
    [Theory]
    [InlineData("Portal", "portk")]        // wrong last letter
    [InlineData("Portal", "prtal")]        // missing letter
    [InlineData("Docker Desktop", "dokcer")] // swapped letters
    [InlineData("Docker Desktop", "dekstop")] // a later word
    [InlineData("ShuffleTracking", "trakcing")] // a word inside camel case
    [InlineData("KeePassXC", "keepas")]    // one letter short of the start
    [InlineData("Visual Studio Code", "visaul")]
    [InlineData("WinSpace-Setup", "winspcae")]
    [InlineData("Documentation", "documantaton")] // long words allow two slips
    public void Near_misses_match(string name, string typed) => Assert.True(Typo.Near(name, typed));

    [Theory]
    [InlineData("Portal", "pot")]          // under four letters: exact only
    [InlineData("Portal", "pxrtk")]        // two slips in a short word
    [InlineData("Slack", "porta")]
    [InlineData("api-server", "pise")]     // not at a word start
    [InlineData("Docker", "dockerfile")]   // far longer than the word
    public void Others_do_not(string name, string typed) => Assert.False(Typo.Near(name, typed));

    [Theory]
    [InlineData("portal", "portal", 0)]
    [InlineData("portal", "portk", 2)]     // stopped past the limit of 1
    [InlineData("porta", "portk", 1)]
    [InlineData("dokcer", "docker", 1)]    // a swap counts once
    [InlineData("PORTA", "portk", 1)]      // case is ignored
    public void Distance_counts_slips(string a, string b, int expected) => Assert.Equal(expected, Typo.Distance(a, b, 1));

    [Fact]
    public void Search_finds_a_saved_project_despite_a_typo()
    {
        var portal = new SearchItem(SearchKind.Project, "Portal", @"E:\code\Portal", SearchSource.Saved);
        var slack = new SearchItem(SearchKind.App, "Slack", @"C:\Apps\Slack.lnk", SearchSource.Apps);
        var ranked = SearchRanker.Rank(new[] { slack, portal }, "portk", new SearchHistory(), DateTime.UtcNow);
        Assert.Equal("Portal", Assert.Single(ranked).Item.Name);
    }

    [Fact]
    public void Search_finds_an_app_despite_a_typo_but_exact_text_ranks_first()
    {
        var docker = new SearchItem(SearchKind.App, "Docker Desktop", @"C:\Apps\Docker.lnk", SearchSource.Apps);
        var dock = new SearchItem(SearchKind.App, "Dokcer Tools", @"C:\Apps\Tools.lnk", SearchSource.Apps);
        var ranked = SearchRanker.Rank(new[] { docker, dock }, "dokcer", new SearchHistory(), DateTime.UtcNow);
        Assert.Equal(new[] { "Dokcer Tools", "Docker Desktop" }, ranked.Select(r => r.Item.Name));
    }

    [Fact]
    public void Drive_index_finds_near_misses_when_nothing_matches_exactly()
    {
        var disk = new Dictionary<string, (string, bool)[]>(StringComparer.OrdinalIgnoreCase)
        {
            [@"D:\"] = new[] { ("Code", true), ("portrait.jpg", false) },
            [@"D:\Code"] = new[] { ("Portal", true), ("api", true) },
        };
        IEnumerable<(string, bool)> List(string path) =>
            disk.TryGetValue(path.TrimEnd('\\').Length == 2 ? path.TrimEnd('\\') + "\\" : path.TrimEnd('\\'), out var e) ? e : Array.Empty<(string, bool)>();
        var index = FileIndex.Build(new[] { @"D:\" }, List);

        var found = index.Search("portk");
        Assert.Equal(@"D:\Code\Portal", found[0].Path);          // folders first
        Assert.Contains(found, f => f.Name == "portrait.jpg");   // "port" + one extra letter
        Assert.Empty(index.Search("pxrtk"));
    }
}

public class PhoneticTests
{
    [Theory]
    [InlineData("Phone Link", "fone")]
    [InlineData("Kubernetes", "kubernets")]
    [InlineData("Photoshop", "fotoshop")]
    [InlineData("Excel", "exsel")]
    [InlineData("Knowledge base", "nowledge")]
    [InlineData("ShuffleTracking", "shufel")]       // a word inside camel case, start of its sound
    public void Sound_alikes_match(string name, string typed) => Assert.True(Phonetic.Near(name, typed));

    [Theory]
    [InlineData("Phone Link", "fo")]                // too short
    [InlineData("Slack", "teams")]
    [InlineData("Docker", "dart")]
    [InlineData("SuccessMessage", "zzqqx")]         // same rough sound key, nothing like it spelled
    public void Others_do_not(string name, string typed) => Assert.False(Phonetic.Near(name, typed));

    [Theory]
    [InlineData("phone", "fone")]
    [InlineData("knight", "nite")]
    [InlineData("city", "sity")]
    [InlineData("check", "chek")]
    public void Same_sound_same_key(string a, string b) => Assert.Equal(Phonetic.Key(a), Phonetic.Key(b));

    [Fact]
    public void Exact_then_typo_then_sound_alike()
    {
        var items = new[]
        {
            new SearchItem(SearchKind.App, "Phone Link", @"C:\Apps\Phone.lnk", SearchSource.Apps),   // sounds like it
            new SearchItem(SearchKind.App, "Fonts", @"C:\Apps\Fonts.lnk", SearchSource.Apps),        // "fon" + 1 letter: a typo
            new SearchItem(SearchKind.App, "Fone Tool", @"C:\Apps\Fone.lnk", SearchSource.Apps),     // exact
            new SearchItem(SearchKind.App, "Slack", @"C:\Apps\Slack.lnk", SearchSource.Apps),        // nothing
        };
        var ranked = SearchRanker.Rank(items, "fone", new SearchHistory(), DateTime.UtcNow);
        Assert.Equal(new[] { "Fone Tool", "Fonts", "Phone Link" }, ranked.Select(r => r.Item.Name));
    }
}
