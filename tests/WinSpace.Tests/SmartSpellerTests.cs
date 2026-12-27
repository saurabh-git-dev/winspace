using WinSpace.Core;

namespace WinSpace.Tests;

public class SmartSpellerTests
{
    // ---------------------------------------------------------------- small, hand-made data

    private static WordFrequency SmallWords() => WordFrequency.Parse(new[]
    {
        "the 23135851162", "from 2275595356", "form 201395192", "foam 8915164",
        "spelling 7368045", "smelling 900000", "world 300000000", "would 1000000000",
        "hello 50000000", "cat 30000000", "car 60000000", "cart 9000000", "don't 400000000",
        "receive 60000000", "john 90000000",
        "nice 40000000", "and 12997637966", "run 80000000", "now 400000000", "like 300000000",
    });

    private static readonly Dictionary<string, string[]> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        ["recieve"] = new[] { "receive" },
        ["achive"] = new[] { "achieve", "archive" },
    };

    private static SmartSpeller Speller(
        Dictionary<string, string>? typos = null, string[]? ignore = null, Func<string, bool>? valid = null,
        Func<string, IReadOnlyList<string>>? extra = null) =>
        new(SmallWords(), Common, typos, ignore, valid, extra);

    [Fact]
    public void Your_typos_can_capitalize_acronyms()
    {
        var speller = Speller(new(StringComparer.OrdinalIgnoreCase) { ["json"] = "JSON", ["mcps"] = "MCPs" });
        var fixes = speller.Check("json Json mcps").Select(i => i.Fix).ToList();
        Assert.Equal(new[] { "JSON", "JSON", "MCPs" }, fixes);
        Assert.Empty(speller.Check("JSON and MCPs")); // already right: left alone
    }

    [Fact]
    public void Your_typos_apply_to_words_with_digits()
    {
        var speller = Speller(new(StringComparer.OrdinalIgnoreCase) { ["ec2"] = "EC2" });
        var issue = Assert.Single(speller.Check("run the cat ec2, now"));
        Assert.Equal("EC2", issue.Fix);
        Assert.Equal(12, issue.Start);
        Assert.Equal(3, issue.Length);
        Assert.DoesNotContain(speller.Check("EC2 and ec2.amazonaws.com and src/ec2 and v2"), i => i.Source == "your typos"); // right already, or part of a name or path
    }

    [Fact]
    public void Known_words_are_fine()
    {
        Assert.Empty(Speller().Check("hello world, the cat"));
    }

    [Fact]
    public void Clear_single_typo_is_fixed_without_asking()
    {
        var issue = Assert.Single(Speller().Check("nice speling"));
        Assert.Equal(Verdict.Fixed, issue.Verdict);
        Assert.Equal("spelling", issue.Fix);
        Assert.Equal(5, issue.Start);
        Assert.Equal(7, issue.Length);
    }

    [Fact]
    public void Swapped_letters_count_as_one_edit()
    {
        Assert.Equal(1, WordFrequency.Distance("wrold", "world", 2));
        Assert.Equal(2, WordFrequency.Distance("fomr", "from", 2));
        Assert.Equal(-1, WordFrequency.Distance("abc", "xyzw", 2));
        Assert.Equal("world", Speller().CheckWord("wrold")!.Fix);
    }

    [Fact]
    public void Close_candidates_ask_the_user()
    {
        // "cas" is one edit from both "cat" and "car", which are similarly common.
        var issue = Speller().CheckWord("cas")!;
        Assert.Equal(Verdict.Choose, issue.Verdict);
        Assert.Contains("car", issue.Choices);
        Assert.Contains("cat", issue.Choices);
        Assert.Equal("car", issue.Choices[0]); // the more common one first
    }

    [Fact]
    public void Common_typo_list_wins_and_keeps_case()
    {
        var issue = Speller().CheckWord("Recieve")!;
        Assert.Equal(Verdict.Fixed, issue.Verdict);
        Assert.Equal("Receive", issue.Fix);
        Assert.Equal("common typo", issue.Source);
    }

    [Fact]
    public void Common_typo_with_two_fixes_asks()
    {
        var issue = Speller().CheckWord("achive")!;
        Assert.Equal(Verdict.Choose, issue.Verdict);
        Assert.Equal(new[] { "achieve", "archive" }, issue.Choices);
    }

    [Fact]
    public void Your_typos_come_first()
    {
        var issue = Speller(typos: new() { ["hellow"] = "hello there" }).CheckWord("hellow")!;
        Assert.Equal("hello there", issue.Fix);
        Assert.Equal("your typos", issue.Source);
    }

    [Fact]
    public void Never_change_words_are_left_alone()
    {
        var s = Speller(ignore: new[] { "kubectl" });
        Assert.Empty(s.Check("run kubectl now"));
        s.Ignore("nginx");
        Assert.Empty(s.Check("nginx"));
    }

    [Fact]
    public void Acronyms_and_camel_case_are_left_alone()
    {
        Assert.Empty(Speller().Check("ASAP the iPhone and WinSpace"));
    }

    [Fact]
    public void Possessives_and_contractions_are_fine()
    {
        Assert.Empty(Speller().Check("John's cat, don't"));
        Assert.Empty(Speller().Check("John’s cat"));
    }

    [Fact]
    public void Windows_checker_can_vouch_for_rare_words()
    {
        var s = Speller(valid: w => w == "spieling");
        Assert.Empty(s.Check("spieling"));
    }

    [Fact]
    public void Extra_suggestions_are_merged()
    {
        var s = Speller(extra: w => new[] { "hullabaloo" });
        var issue = s.CheckWord("hullabaloooo")!;
        Assert.Contains("hullabaloo", issue.Choices);
    }

    [Fact]
    public void Unknown_word_without_candidates_is_reported()
    {
        var issue = Speller().CheckWord("qzxvbnm")!;
        Assert.Equal(Verdict.NoSuggestion, issue.Verdict);
        Assert.Empty(issue.Choices);
    }

    [Theory]
    [InlineData("see https://www.exmaple.com/pagge now")]
    [InlineData("mail jhon@exmaple.org")]
    [InlineData(@"open C:\Usrs\docs")]
    [InlineData("call my_funtcion()")]
    [InlineData("version v2beta3")]
    [InlineData("file setings.json")]
    public void Urls_paths_and_code_are_never_touched(string text)
    {
        var s = Speller();
        var issues = s.Check(text);
        Assert.DoesNotContain(issues, i => i.Word is "exmaple" or "pagge" or "jhon" or "Usrs" or "funtcion" or "setings" or "beta");
    }

    [Fact]
    public void Sentence_end_punctuation_is_still_checked()
    {
        var issue = Assert.Single(Speller().Check("I like speling."));
        Assert.Equal("spelling", issue.Fix);
    }

    [Fact]
    public void Apply_replaces_from_the_end()
    {
        var text = "teh speling";
        var result = SmartSpeller.Apply(text, new[] { new TextEdit(0, 3, "the"), new TextEdit(4, 7, "spelling") });
        Assert.Equal("the spelling", result);
    }

    [Fact]
    public void Parses_common_typo_lines()
    {
        var map = CommonMisspellings.Parse(new[] { "# comment", "", "abotu->about", "achive->achieve, archive", "bad line", "->x", "y->" });
        Assert.Equal(2, map.Count);
        Assert.Equal(new[] { "achieve", "archive" }, map["ACHIVE"]);
    }

    [Fact]
    public void Parses_frequency_lines_with_bom_and_duplicates()
    {
        var f = WordFrequency.Parse(new[] { "\uFEFFthe 100", "The 50", "junk", "x notanumber" });
        Assert.Equal(1, f.Count);
        Assert.Equal(100, f.CountOf("THE"));
    }

    // ---------------------------------------------------------------- the real English data

    private static readonly Lazy<SmartSpeller> Real = new(() =>
        new SmartSpeller(WordFrequency.LoadEnglish(), CommonMisspellings.LoadEnglish()));

    [Fact]
    public void Real_data_loads()
    {
        Assert.True(WordFrequency.LoadEnglish().Count > 80_000);
        Assert.True(CommonMisspellings.LoadEnglish().Count > 4_000);
    }

    [Theory]
    [InlineData("teh", "the")]
    [InlineData("recieve", "receive")]
    [InlineData("becuase", "because")]
    [InlineData("definately", "definitely")]
    [InlineData("speling", "spelling")]
    [InlineData("wrold", "world")]
    [InlineData("tommorow", "tomorrow")]
    [InlineData("seperate", "separate")]
    [InlineData("acommodate", "accommodate")]
    [InlineData("occured", "occurred")]
    [InlineData("Thier", "Their")]
    [InlineData("langauge", "language")]
    [InlineData("knowlege", "knowledge")]
    [InlineData("enviroment", "environment")]
    public void Real_data_fixes_everyday_typos(string typo, string expected)
    {
        var issue = Real.Value.CheckWord(typo);
        Assert.NotNull(issue);
        if (issue!.Verdict == Verdict.Fixed) Assert.Equal(expected, issue.Fix);
        else Assert.Equal(expected, issue.Choices.FirstOrDefault()); // if it asks, the right word is the first choice
    }

    [Theory]
    [InlineData("dont", "don't")]
    [InlineData("Doesnt", "Doesn't")]
    [InlineData("theyre", "they're")]
    [InlineData("youre", "you're")]
    [InlineData("shouldnt", "shouldn't")]
    public void Real_data_restores_missing_apostrophes(string typo, string expected)
    {
        var issue = Real.Value.CheckWord(typo)!;
        Assert.Equal(Verdict.Fixed, issue.Verdict);
        Assert.Equal(expected, issue.Fix);
    }

    [Theory]
    [InlineData("cant")]  // a real word (hypocritical talk): left alone
    [InlineData("wont")]
    [InlineData("well")]
    public void Real_words_are_not_turned_into_contractions(string word)
    {
        Assert.Null(Real.Value.CheckWord(word));
    }

    [Fact]
    public void Real_data_mostly_fixes_without_asking()
    {
        string[] typos = { "teh", "recieve", "becuase", "speling", "wrold", "tommorow", "seperate", "occured", "langauge", "knowlege", "enviroment", "definately" };
        var sure = typos.Count(t => Real.Value.CheckWord(t)?.Verdict == Verdict.Fixed);
        Assert.True(sure >= 10, $"only {sure} of {typos.Length} fixed without asking");
    }

    [Fact]
    public void Real_data_leaves_a_normal_sentence_alone()
    {
        Assert.Empty(Real.Value.Check("The quick brown fox jumps over the lazy dog, and I don't think it's going to stop today."));
    }

    [Fact]
    public void Real_data_lookup_is_fast()
    {
        var speller = Real.Value;
        speller.CheckWord("xyzzyq"); // warm up
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var w in new[] { "speling", "wrold", "langauge", "knowlege", "enviroment", "xyzzyq", "abcdefgh", "thsi", "mispeled", "keybaord" })
            speller.CheckWord(w);
        Assert.True(sw.ElapsedMilliseconds < 1500, $"took {sw.ElapsedMilliseconds} ms");
    }
}
