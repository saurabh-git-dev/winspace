using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

/// <summary>The badge's fixes go onto the box's text as copied, which rich editors format their own way.</summary>
public class BadgeRebaseTests
{
    private static TextEdit Fix(string text, string word, string with) => new(text.IndexOf(word, StringComparison.Ordinal), word.Length, with);

    [Fact]
    public void Same_text_gets_the_fix()
    {
        const string text = "teh cat sat";
        Assert.Equal("the cat sat", Badge.Rebase(text, text, new[] { Fix(text, "teh", "the") }));
    }

    [Fact]
    public void Blank_lines_added_by_the_editor_are_kept()
    {
        // Read as one line break between paragraphs; copied with a blank line between them.
        const string read = "Hello tehre\nSecond paragrph here";
        const string copied = "Hello tehre\n\nSecond paragrph here";
        var result = Badge.Rebase(read, copied, new[] { Fix(read, "tehre", "there"), Fix(read, "paragrph", "paragraph") });
        Assert.Equal("Hello there\n\nSecond paragraph here", result);
    }

    [Fact]
    public void Windows_line_endings_and_trailing_newline_are_kept()
    {
        const string read = "one twoo\nthree";
        const string copied = "one twoo\r\nthree\r\n";
        Assert.Equal("one two\r\nthree\r\n", Badge.Rebase(read, copied, new[] { Fix(read, "twoo", "two") }));
    }

    [Fact]
    public void Invisible_characters_are_skipped()
    {
        const string read = "a smal fix";
        const string copied = "\u200Ba smal\u00A0fix\uFEFF";
        Assert.Equal("\u200Ba small\u00A0fix\uFEFF", Badge.Rebase(read, copied, new[] { Fix(read, "smal", "small") }));
    }

    [Fact]
    public void Missing_spaces_on_either_side_are_fine()
    {
        const string read = "line one\n\nline twoo";
        const string copied = "line one\nline twoo";
        Assert.Equal("line one\nline two", Badge.Rebase(read, copied, new[] { Fix(read, "twoo", "two") }));
    }

    [Fact]
    public void Fixes_that_span_a_line_break_cover_the_copied_break()
    {
        const string read = "end.\nstart";
        const string copied = "end.\n\nstart";
        var edit = new TextEdit(3, 3, ". S"); // ".\ns" -> ". S"
        Assert.Equal("end. Start", Badge.Rebase(read, copied, new[] { edit }));
    }

    [Fact]
    public void Insertions_land_in_the_right_place()
    {
        const string read = "Hi there\nhow are you";
        const string copied = "Hi there\n\nhow are you";
        Assert.Equal("Hi, there\n\nhow are you?", Badge.Rebase(read, copied, new[] { new TextEdit(2, 0, ","), new TextEdit(read.Length, 0, "?") }));
    }

    [Theory]
    [InlineData("hello world", "hello word")]   // a letter differs
    [InlineData("hello world", "hello world!")] // copied has more text
    [InlineData("hello world", "hello")]        // copied has less
    [InlineData("hello world", null)]           // nothing copied
    public void Different_text_is_refused(string read, string? copied)
    {
        Assert.Null(Badge.Rebase(read, copied, new[] { Fix(read, "hello", "Hello") }));
    }

    [Fact]
    public void No_edits_returns_the_copied_text_unchanged()
    {
        Assert.Equal("a\n\nb", Badge.Rebase("a\nb", "a\n\nb", Array.Empty<TextEdit>()));
    }
}
