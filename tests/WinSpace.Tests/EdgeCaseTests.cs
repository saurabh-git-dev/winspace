using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

/// <summary>Odd input the search, near-miss matching and settings must survive.</summary>
public class EdgeCaseTests
{
    private static readonly DateTime Now = DateTime.UtcNow;

    private static SearchItem App(string name) => new(SearchKind.App, name, $@"C:\Apps\{name}.lnk", SearchSource.Apps);
    private static SearchItem Saved(string name) => new(SearchKind.Project, name, $@"E:\code\{name}", SearchSource.Saved);

    private static readonly SearchItem[] Items =
    {
        App("Docker Desktop"), App("Slack"), App("Visual Studio Code"), App("C++ Builder"), App("7-Zip"),
        App("Café Manager"), App("ÜberTool"), Saved("Portal"), Saved("api-server"), Saved("ShuffleTracking"),
    };

    private static IReadOnlyList<RankedItem> Rank(string? q) => SearchRanker.Rank(Items, q, new SearchHistory(), Now);

    // ---------------------------------------------------------------- search queries

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void Empty_queries_list_everything_without_crashing(string? q) => Assert.Equal(Items.Length, Rank(q).Count);

    [Theory]
    [InlineData("!!!")]
    [InlineData("\\\\")]
    [InlineData("..")]
    [InlineData("[]{}()")]
    [InlineData("😀")]
    [InlineData("\0")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void Junk_finds_nothing_and_does_not_crash(string q) => Assert.Empty(Rank(q));

    [Fact]
    public void A_very_long_query_is_fine() => Rank(new string('a', 5000));

    [Theory]
    [InlineData("DOCKER", "Docker Desktop")]
    [InlineData("dOcKeR", "Docker Desktop")]
    [InlineData("c++", "C++ Builder")]
    [InlineData("7-zip", "7-Zip")]
    [InlineData("7z", "7-Zip")]
    [InlineData("café", "Café Manager")]
    [InlineData("über", "ÜberTool")]
    [InlineData("  slack  ", "Slack")]
    [InlineData("api server", "api-server")]
    [InlineData("tracking", "ShuffleTracking")]
    public void Odd_but_real_queries_find_their_item(string q, string expected) => Assert.Equal(expected, Rank(q)[0].Item.Name);

    [Fact]
    public void One_letter_finds_by_start_and_no_typo_guessing()
    {
        var names = Rank("s").Select(r => r.Item.Name).ToList();
        Assert.Contains("Slack", names);
        Assert.Contains("ShuffleTracking", names);
        Assert.DoesNotContain("Docker Desktop", names.Take(2));
    }

    [Fact]
    public void Every_word_must_match()
    {
        Assert.Empty(Rank("docker slack"));
        Assert.Equal("Docker Desktop", Rank("desk dock")[0].Item.Name);
    }

    [Fact]
    public void Wildcards_still_win_over_near_misses() => Assert.Equal(new[] { "Docker Desktop" }, Rank("dock*top").Select(r => r.Item.Name));

    // ---------------------------------------------------------------- near misses

    [Theory]
    [InlineData("Portal", "oprtal")]    // first two letters swapped
    [InlineData("Portal", "ortal")]     // first letter missing
    [InlineData("Portal", "pportal")]   // a doubled letter
    [InlineData("Portal", "PORTK")]     // shouting
    [InlineData("Portal", "portla")]    // last two swapped
    [InlineData("Portal", "xortal")]    // first letter wrong: still one slip
    [InlineData("api-server", "servr")] // a word after a dash
    [InlineData("ShuffleTracking", "shufle")] // camel case, first word
    [InlineData("my_project_v2", "projcet")]  // snake case
    public void Typo_edge_cases_match(string name, string typed) => Assert.True(Typo.Near(name, typed));

    [Theory]
    [InlineData("Portal", "xyrtal")]    // two slips in a six-letter word: too far
    [InlineData("Portal", "")]
    [InlineData("", "portal")]
    [InlineData("P", "portal")]
    [InlineData("Portal", "port al")]   // a space is not a letter slip worth guessing
    [InlineData("Portal", "1234")]
    public void Typo_edge_cases_do_not_match(string name, string typed) => Assert.False(typed.Length > 1 && Typo.Near(name, typed));

    [Fact]
    public void Typo_handles_names_shorter_than_the_typed_word()
    {
        Assert.False(Typo.Near("Go", "goland"));
        Assert.True(Typo.Near("Gola", "golan"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("!!!")]
    [InlineData("123")]
    [InlineData("😀😀😀")]
    [InlineData("aeiou")]
    public void Sound_keys_never_crash(string word) => Phonetic.Key(word);

    [Theory]
    [InlineData("Phone", "aeiou")]      // vowels only: no sound to compare
    [InlineData("Phone", "!!!")]
    [InlineData("", "phone")]
    [InlineData("😀 Phone", "😀😀")]
    public void Sound_alike_edge_cases_do_not_match(string name, string typed) => Assert.False(Phonetic.Near(name, typed));

    [Fact]
    public void Sound_alikes_work_past_emoji_and_symbols() => Assert.True(Phonetic.Near("😀 Phone-Link", "fone"));

    [Fact]
    public void Distance_with_empty_strings()
    {
        Assert.Equal(0, Typo.Distance("", "", 2));
        Assert.Equal(2, Typo.Distance("", "ab", 2));
        Assert.Equal(3, Typo.Distance("", "abcdef", 2)); // stops past the limit
    }

    [Fact]
    public void Drive_index_survives_odd_queries()
    {
        var disk = new Dictionary<string, (string, bool)[]>(StringComparer.OrdinalIgnoreCase)
        {
            [@"D:\"] = new[] { ("Café", true), ("a", false), ("~$temp.docx", false), ("名前", true) },
        };
        IEnumerable<(string, bool)> List(string path) =>
            disk.TryGetValue(path.TrimEnd('\\').Length == 2 ? path.TrimEnd('\\') + "\\" : path.TrimEnd('\\'), out var e) ? e : Array.Empty<(string, bool)>();
        var index = FileIndex.Build(new[] { @"D:\" }, List);
        foreach (var q in new[] { "", " ", "a", "\n", "\\", "*", "**", "?", "😀😀😀😀", new string('x', 3000), "~$", "名前" })
            index.Search(q);
        Assert.Equal("Café", index.Search("cafe")[0].Name);     // e for é: one slip
        Assert.Equal("名前", Assert.Single(index.Search("名前")).Name);
        Assert.Empty(index.Search("*"));                        // "*" alone would list everything
    }

    // ---------------------------------------------------------------- theme settings

    [Theory]
    [InlineData("""{ "appearance": { "panelTheme": "Neon", "quickBarTheme": 42 } }""")]
    [InlineData("""{ "appearance": { "panelTheme": null, "quickBarTheme": null } }""")]
    [InlineData("""{ "appearance": null }""")]
    [InlineData("""{ }""")]
    public void Broken_theme_settings_fall_back(string json)
    {
        AppConfig? config;
        try { config = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json, ConfigStore.Options); }
        catch (System.Text.Json.JsonException) { return; } // the store rejects the file and keeps the last good one
        var a = config!.Normalize().Appearance;
        Assert.True(Enum.IsDefined(a.PanelTheme));
        Assert.True(Enum.IsDefined(a.QuickBarTheme));
    }

    [Theory]
    [InlineData("auto", ColorMode.Auto)]
    [InlineData("DARK", ColorMode.Dark)]
    [InlineData("Light", ColorMode.Light)]
    public void Theme_names_are_read_in_any_case(string value, ColorMode expected)
    {
        var json = $$"""{ "appearance": { "panelTheme": "{{value}}" } }""";
        var a = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json, ConfigStore.Options)!.Normalize().Appearance;
        Assert.Equal(expected, a.PanelTheme);
    }

    [Theory]
    [InlineData(-5, WindowCorners.Square)]
    [InlineData(5, WindowCorners.Small)]
    [InlineData(6, WindowCorners.Round)]
    [InlineData(999, WindowCorners.Round)]
    public void Odd_corner_values_map_sensibly(int radius, WindowCorners expected) =>
        Assert.Equal(expected, new AppearanceConfig { CornerRadius = radius }.Normalize().CornerStyle());
}

public class SystemDriveIndexTests
{
    [Theory]
    [InlineData(@"C:\Windows\System32\drivers\etc\hosts")]
    [InlineData(@"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Program Files (x86)\App\x.dll")]
    [InlineData(@"C:\ProgramData\Vendor\log.txt")]
    [InlineData(@"C:\$Recycle.Bin\S-1\file")]
    [InlineData(@"C:\Users\you\AppData\Local\Temp\x.tmp")]
    [InlineData(@"D:\code\web\node_modules\left-pad\index.js")]
    public void Changes_in_left_out_folders_are_ignored(string path) => Assert.True(FileIndex.InSkippedFolder(path));

    [Theory]
    [InlineData(@"C:\Users\you\Documents\report.pdf")]
    [InlineData(@"C:\code\portal\readme.md")]
    [InlineData(@"C:\Windows-notes.txt")]                  // a file named like a system folder
    [InlineData(@"D:\Backup\Windows\notes.txt")]           // "Windows" deeper down is yours
    [InlineData(@"C:\Users\you\Projects\Program Files\x")] // so is a "Program Files" inside your folders
    public void Changes_in_your_folders_count(string path) => Assert.False(FileIndex.InSkippedFolder(path));

    [Fact]
    public void Walking_C_skips_Windows_programs_and_app_data()
    {
        var disk = new Dictionary<string, (string, bool)[]>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\"] = new[] { ("Windows", true), ("Program Files", true), ("ProgramData", true), ("$Recycle.Bin", true), ("Users", true), ("code", true), ("notes.txt", false) },
            [@"C:\Windows"] = new[] { ("explorer.exe", false) },
            [@"C:\Program Files"] = new[] { ("Tool", true) },
            [@"C:\Users"] = new[] { ("you", true) },
            [@"C:\Users\you"] = new[] { ("AppData", true), ("Documents", true) },
            [@"C:\Users\you\AppData"] = new[] { ("cache.bin", false) },
            [@"C:\Users\you\Documents"] = new[] { ("Windows", true), ("report.pdf", false) },
            [@"C:\code"] = new[] { ("portal", true) },
        };
        IEnumerable<(string, bool)> List(string path) => disk.TryGetValue(path, out var e) ? e : Array.Empty<(string, bool)>();
        var index = FileIndex.Build(new[] { @"C:\" }, List);
        Assert.Empty(index.Search("explorer"));
        Assert.Empty(index.Search("cache"));
        Assert.Empty(index.Search("Tool"));
        Assert.Equal(@"C:\code\portal", index.Search("portal")[0].Path);
        Assert.Equal(@"C:\Users\you\Documents\report.pdf", index.Search("report")[0].Path);
        Assert.Equal(@"C:\Users\you\Documents\Windows", Assert.Single(index.Search("windows")).Path); // your own "Windows" folder stays
    }
}

public class ListingTests
{
    private static RankedItem File(int i) => new(new SearchItem(SearchKind.File, $"clip{i}.mp4", $@"E:\v\clip{i}.mp4", SearchSource.Local), 100 - i * 0.01);

    [Fact]
    public void A_typed_search_shows_the_top_ten_files()
    {
        var ranked = Enumerable.Range(0, 300).Select(File).ToList();
        Assert.Equal(11, SearchLayout.Arrange(ranked).Count); // best match + 10
    }

    [Fact]
    public void A_pattern_lists_them_all_up_to_the_limit()
    {
        Assert.Equal(300, SearchLayout.Arrange(Enumerable.Range(0, 300).Select(File).ToList(), listing: true).Count);
        Assert.Equal(SearchLayout.ListingLimit + 1, SearchLayout.Arrange(Enumerable.Range(0, 900).Select(File).ToList(), listing: true).Count);
    }

    [Theory]
    [InlineData(11, 11, "11")]
    [InlineData(11, 85, "11 of 85")]
    [InlineData(0, 0, "0")]
    public void Count_says_when_more_were_found(int shown, int found, string expected) => Assert.Equal(expected, SearchLayout.CountText(shown, found));
}
