using WinSpace.Core;

namespace WinSpace.Tests;

public class TextCorrectorTests
{
    /// <summary>A fake spell checker that knows a fixed set of misspellings.</summary>
    private sealed class FakeProvider : ISpellingProvider
    {
        private readonly Dictionary<string, string[]> _suggestions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["speling"] = new[] { "spelling", "spieling" },
            ["wrold"] = new[] { "world" },
            ["xqzt"] = Array.Empty<string>(),
        };

        public List<string> Suggested { get; } = new();

        public IReadOnlyList<SpellingIssue> Check(string text)
        {
            var issues = new List<SpellingIssue>();
            foreach (var word in _suggestions.Keys)
            {
                var i = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
                if (i >= 0) issues.Add(new SpellingIssue(i, word.Length, SpellAction.GetSuggestions, null));
            }
            var repeat = text.IndexOf("the the", StringComparison.Ordinal);
            if (repeat >= 0) issues.Add(new SpellingIssue(repeat + 4, 3, SpellAction.Delete, null));
            var colour = text.IndexOf("colour", StringComparison.Ordinal);
            if (colour >= 0) issues.Add(new SpellingIssue(colour, 6, SpellAction.Replace, "color"));
            return issues;
        }

        public IReadOnlyList<string> Suggest(string word)
        {
            Suggested.Add(word);
            return _suggestions.TryGetValue(word, out var s) ? s : Array.Empty<string>();
        }
    }

    private static TextCorrector Corrector(FakeProvider? p = null, Dictionary<string, string>? typos = null) =>
        new(p ?? new FakeProvider(), typos);

    [Fact]
    public void Fixes_single_word_with_top_suggestion()
    {
        var r = Corrector().Correct("speling");
        Assert.Equal("spelling", r.Text);
        Assert.Equal(new TextChange("speling", "spelling"), Assert.Single(r.Changes));
    }

    [Fact]
    public void Fixes_several_words_in_a_sentence()
    {
        var r = Corrector().Correct("hello wrold, nice speling!");
        Assert.Equal("hello world, nice spelling!", r.Text);
        Assert.Equal(new[] { "wrold", "speling" }, r.Changes.Select(c => c.From));
    }

    [Fact]
    public void Keeps_capitalisation()
    {
        Assert.Equal("Spelling", Corrector().Correct("Speling").Text);
        Assert.Equal("WORLD", Corrector().Correct("WROLD").Text);
    }

    [Fact]
    public void Applies_replace_action()
    {
        Assert.Equal("a color", Corrector().Correct("a colour").Text);
    }

    [Fact]
    public void Removes_repeated_word_and_its_space()
    {
        var r = Corrector().Correct("on the the table");
        Assert.Equal("on the table", r.Text);
        Assert.True(r.Changed);
    }

    [Fact]
    public void Leaves_word_without_suggestions_alone()
    {
        var r = Corrector().Correct("xqzt");
        Assert.Equal("xqzt", r.Text);
        Assert.False(r.Changed);
    }

    [Fact]
    public void Correct_text_is_unchanged()
    {
        var r = Corrector().Correct("all good here");
        Assert.Equal("all good here", r.Text);
        Assert.False(r.Changed);
    }

    [Fact]
    public void User_typos_apply_first_on_whole_words_only()
    {
        var c = Corrector(typos: new() { ["teh"] = "the", ["adn"] = "and" });
        var r = c.Correct("Teh cat adn tehran");
        Assert.Equal("The cat and tehran", r.Text);
        Assert.Equal(2, r.Changes.Count);
    }

    [Fact]
    public void User_typos_ignore_blank_entries()
    {
        var c = Corrector(typos: new() { [" "] = "x", ["ok"] = "ok" });
        Assert.False(c.Correct("ok fine").Changed);
    }

    [Fact]
    public void Works_with_no_spell_checker()
    {
        var c = new TextCorrector(NoSpellingProvider.Instance, new Dictionary<string, string> { ["wiht"] = "with" });
        Assert.Equal("with you", c.Correct("wiht you").Text);
    }

    [Fact]
    public void Ignores_out_of_range_issues_from_provider()
    {
        var bad = new BadProvider();
        var r = new TextCorrector(bad).Correct("abc");
        Assert.Equal("abc", r.Text);
    }

    private sealed class BadProvider : ISpellingProvider
    {
        public IReadOnlyList<SpellingIssue> Check(string text) => new[]
        {
            new SpellingIssue(-1, 2, SpellAction.Replace, "x"),
            new SpellingIssue(2, 10, SpellAction.Replace, "x"),
            new SpellingIssue(0, 0, SpellAction.Replace, "x"),
        };
        public IReadOnlyList<string> Suggest(string word) => Array.Empty<string>();
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void Empty_input_is_returned_as_is(string input, string _)
    {
        Assert.False(Corrector().Correct(input).Changed);
    }

    [Theory]
    [InlineData("teh", "the", "the")]
    [InlineData("Teh", "the", "The")]
    [InlineData("TEH", "the", "THE")]
    [InlineData("I", "a", "A")]
    [InlineData("iphone", "iPhone", "iPhone")]
    public void Match_case(string original, string replacement, string expected)
    {
        Assert.Equal(expected, TextCorrector.MatchCase(original, replacement));
    }

    [Fact]
    public void Splits_trailing_whitespace()
    {
        Assert.Equal(("word", " \t"), TextCorrector.SplitTrailingWhitespace("word \t"));
        Assert.Equal(("word", ""), TextCorrector.SplitTrailingWhitespace("word"));
        Assert.Equal(("", "  "), TextCorrector.SplitTrailingWhitespace("  "));
    }

    [Theory]
    [InlineData("    var x = 1;\r\n", true)]
    [InlineData("line\n", true)]
    [InlineData("selected words", false)]
    [InlineData("two\nlines\n", false)]
    public void Detects_whole_line_copy(string copied, bool expected)
    {
        Assert.Equal(expected, TextCorrector.LooksLikeWholeLineCopy(copied));
    }

    [Fact]
    public void Default_settings_include_typos_hotkey_and_terminal_exclusions()
    {
        var config = new AppConfig().Normalize();
        Assert.Equal("Ctrl+Shift+Z", config.Hotkeys.FixSpelling);
        Assert.True(HotkeyParser.TryParse(config.Hotkeys.FixSpelling, out _));
        Assert.Equal("the", config.Spelling.Typos["teh"]);
        Assert.Contains("WindowsTerminal", config.Spelling.ExcludedApps);
    }

    [Fact]
    public void Old_settings_file_without_spelling_section_gets_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), "winspace-old-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "hotkeys": { "quickBar": "Alt+`", "screenshot": "Ctrl+Alt+S" }, "items": [] }""");
            var config = ConfigStore.Load(path, () => throw new InvalidOperationException());
            Assert.Equal("Ctrl+Shift+Z", config.Hotkeys.FixSpelling);
            Assert.Equal("Ctrl+Alt+Z", config.Hotkeys.Screenshot); // old Ctrl+Alt+S default is moved on
            Assert.Equal("Ctrl+Alt+X", config.Hotkeys.Record);
            Assert.Equal("en-US", config.Spelling.Language);
            Assert.NotEmpty(config.Spelling.Typos);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
