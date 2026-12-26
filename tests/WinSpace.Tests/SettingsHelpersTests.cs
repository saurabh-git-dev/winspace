using WinSpace.Core;

namespace WinSpace.Tests;

public class SettingsHelpersTests
{
    [Fact]
    public void Save_keeps_badge_moves_and_words_added_while_the_window_was_open()
    {
        var opened = new AppConfig().Normalize();
        opened.Spelling.BadgeOffsets["Notepad"] = new BadgeOffset { X = -10, Y = -10 };
        opened.Spelling.NeverChange.Add("kubectl");

        var edited = ConfigCopy.Clone(opened);
        edited.Spelling.NeverChange.Add("nginx"); // typed in the window

        var live = ConfigCopy.Clone(opened);
        live.Spelling.BadgeOffsets["claude"] = new BadgeOffset { X = -40, Y = 5 };   // dragged meanwhile
        live.Spelling.BadgeOffsets["Notepad"] = new BadgeOffset { X = -60, Y = -2 }; // moved meanwhile
        live.Spelling.NeverChange.Add("winspace");                                   // "Add to dictionary" meanwhile

        ConfigCopy.KeepChangesMadeMeanwhile(edited, opened, live);

        Assert.Equal(-40, edited.Spelling.BadgeOffsets["claude"].X);
        Assert.Equal(-60, edited.Spelling.BadgeOffsets["Notepad"].X);
        Assert.Contains("winspace", edited.Spelling.NeverChange);
        Assert.Contains("nginx", edited.Spelling.NeverChange);
    }

    [Fact]
    public void Reset_in_the_window_still_clears_positions_saved_before_it_opened()
    {
        var opened = new AppConfig().Normalize();
        opened.Spelling.BadgeOffsets["Notepad"] = new BadgeOffset { X = -10, Y = -10 };
        var edited = ConfigCopy.Clone(opened);
        edited.Spelling.BadgeOffsets.Clear(); // Reset pressed
        var live = ConfigCopy.Clone(opened);

        ConfigCopy.KeepChangesMadeMeanwhile(edited, opened, live);

        Assert.Empty(edited.Spelling.BadgeOffsets);
    }

    [Theory]
    [InlineData(0x5A, "Z")]
    [InlineData(0x37, "7")]
    [InlineData(0x70, "F1")]
    [InlineData(0x87, "F24")]
    [InlineData(0xC0, "`")]
    [InlineData(0x20, "Space")]
    [InlineData(0x22, "PageDown")]
    public void Key_names_match_the_parser(int vk, string name)
    {
        Assert.Equal(name, HotkeyText.KeyName(vk));
        Assert.True(HotkeyParser.TryParse("Ctrl+" + name, out var hk));
        Assert.Equal((uint)vk, hk.VirtualKey);
    }

    [Theory]
    [InlineData(0x10)] // Shift alone
    [InlineData(0x11)] // Ctrl alone
    [InlineData(0x1B)] // Esc
    [InlineData(0x08)] // Backspace
    public void Unusable_keys_have_no_name(int vk) => Assert.Null(HotkeyText.KeyName(vk));

    [Fact]
    public void Formats_in_a_fixed_order()
    {
        Assert.Equal("Ctrl+Alt+Shift+Win+Z", HotkeyText.Format(true, true, true, true, "Z"));
        Assert.Equal("Alt+`", HotkeyText.Format(false, true, false, false, "`"));
    }

    [Fact]
    public void Word_lists_are_trimmed_and_deduplicated()
    {
        Assert.Equal(new[] { "kubectl", "nginx" }, LineLists.ParseWords(" kubectl \r\n\r\nnginx\nKUBECTL\n"));
        Assert.Empty(LineLists.ParseWords(null));
        Assert.Equal("a" + Environment.NewLine + "b", LineLists.FormatWords(new[] { "a", "b" }));
    }

    [Fact]
    public void Typo_lines_accept_several_arrows()
    {
        var map = LineLists.ParseTypos("teh -> the\nadn → and\nwiht=with\nbrb => be right back\nnot a rule\n-> x\nab ->", out var bad);
        Assert.Equal("the", map["TEH"]);
        Assert.Equal("and", map["adn"]);
        Assert.Equal("with", map["wiht"]);
        Assert.Equal("be right back", map["brb"]);
        Assert.Equal(new[] { "not a rule", "-> x", "ab ->" }, bad);
    }

    [Fact]
    public void Typos_round_trip_through_text()
    {
        var map = new Dictionary<string, string> { ["teh"] = "the", ["adn"] = "and" };
        var again = LineLists.ParseTypos(LineLists.FormatTypos(map), out var bad);
        Assert.Empty(bad);
        Assert.Equal(map.OrderBy(k => k.Key), again.OrderBy(k => k.Key));
    }

    [Fact]
    public void Default_settings_are_valid()
    {
        var c = DefaultConfig.Create(Array.Empty<string>()).Normalize();
        Assert.Empty(SettingsValidator.Validate(c));
    }

    [Fact]
    public void Finds_bad_and_duplicate_shortcuts()
    {
        var c = new AppConfig().Normalize();
        c.Hotkeys.QuickBar = "Ctrl+Alt+Z";      // same as a screenshot key
        c.Hotkeys.FixSpelling = "Z";             // no modifier
        c.Hotkeys.DoubleTap = "Caps";
        var problems = SettingsValidator.Validate(c);
        Assert.Contains(problems, p => p.Contains("both use"));
        Assert.Contains(problems, p => p.StartsWith("Fix spelling: “Z”"));
        Assert.Contains(problems, p => p.StartsWith("Double tap"));
    }

    [Fact]
    public void Finds_bad_clocks_items_and_sizes()
    {
        var c = new AppConfig().Normalize();
        c.Clocks.Add(new ClockConfig { Label = "Mars", TimeZoneId = "Mars/Olympus" });
        c.Items.Add(new LaunchItem { Name = "Docs", Kind = ItemKind.Url, Path = " " });
        c.Screenshot.Width = 5;
        var problems = SettingsValidator.Validate(c);
        Assert.Contains(problems, p => p.StartsWith("Mars:"));
        Assert.Contains(problems, p => p.StartsWith("Docs: choose a path (web address)"));
        Assert.Contains(problems, p => p.StartsWith("Screenshot size"));
    }

    [Fact]
    public void Clone_is_independent()
    {
        var original = DefaultConfig.Create(Array.Empty<string>()).Normalize();
        var copy = ConfigCopy.Clone(original);
        copy.Hotkeys.QuickBar = "Ctrl+Alt+Q";
        copy.Clocks.Clear();
        copy.Spelling.NeverChange.Add("kubectl");
        Assert.NotEqual("Ctrl+Alt+Q", original.Hotkeys.QuickBar);
        Assert.NotEmpty(original.Clocks);
        Assert.DoesNotContain("kubectl", original.Spelling.NeverChange);
    }
}
