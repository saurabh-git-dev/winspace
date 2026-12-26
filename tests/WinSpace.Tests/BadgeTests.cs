using WinSpace.Core;

namespace WinSpace.Tests;

public class BadgeTests
{
    [Fact]
    public void Default_spot_is_just_inside_the_bottom_right_corner()
    {
        Assert.Equal((484, 284), Badge.Center(100, 200, 500, 300, null));
    }

    [Fact]
    public void Saved_offset_is_used_and_kept_near_the_box()
    {
        Assert.Equal((300, 250), Badge.Center(100, 200, 500, 300, new BadgeOffset { X = -200, Y = -50 }));
        // Far away offsets are pulled back to within reach of the box.
        Assert.Equal((100 - Badge.Reach, 300 + Badge.Reach), Badge.Center(100, 200, 500, 300, new BadgeOffset { X = -2000, Y = 900 }));
    }

    [Fact]
    public void Dropping_the_badge_gives_an_offset_that_round_trips()
    {
        var offset = Badge.OffsetFor(100, 200, 500, 300, 130, 210);
        Assert.Equal(-370, offset.X);
        Assert.Equal(-90, offset.Y);
        Assert.Equal((130, 210), Badge.Center(100, 200, 500, 300, offset));
        // The same offset follows the box when it moves or grows.
        Assert.Equal((230, 410), Badge.Center(200, 300, 600, 500, new BadgeOffset { X = -370, Y = -90 }));
    }

    [Fact]
    public void Tone_reflects_what_was_found()
    {
        const string text = "Thsi is a apple";
        var spell = new WordIssue(0, 4, "Thsi", Verdict.Fixed, "This", new[] { "This" }, "t");
        var grammar = new GrammarFinding(8, 1, "an", new[] { "an" });

        Assert.Equal((0, BadgeTone.Clean), Badge.Summarize(ReviewModel.Build(text, Array.Empty<WordIssue>(), Array.Empty<GrammarFinding>())));
        Assert.Equal((2, BadgeTone.Spelling), Badge.Summarize(ReviewModel.Build(text, new[] { spell }, new[] { grammar })));
        Assert.Equal((1, BadgeTone.Grammar), Badge.Summarize(ReviewModel.Build(text, Array.Empty<WordIssue>(), new[] { grammar })));
    }

    [Theory]
    [InlineData("hello\r\nworld  \r\n", "hello\nworld", true)]
    [InlineData("a\u00A0b", "a b", true)]
    [InlineData("hello", "hellp", false)]
    [InlineData(null, "", true)]
    public void Text_comparison_ignores_copy_differences(string? a, string? b, bool same)
    {
        Assert.Equal(same, Badge.SameText(a, b));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("1 2 3", false)]
    [InlineData("a", false)]
    [InlineData("ok", true)]
    public void Only_text_with_words_is_checked(string? text, bool expected)
    {
        Assert.Equal(expected, Badge.HasWords(text));
    }

    [Fact]
    public void Badge_settings_have_defaults()
    {
        var c = new AppConfig { Spelling = new SpellingConfig { BadgeOffsets = null! } }.Normalize();
        Assert.True(c.Spelling.Badge);
        Assert.NotNull(c.Spelling.BadgeOffsets);
    }
}
