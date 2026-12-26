using System.Text;
using WinSpace.Core;

namespace WinSpace.Tests;

public class LspFramingTests
{
    [Fact]
    public async Task Encodes_and_reads_back_messages()
    {
        var a = "{\"id\":1,\"text\":\"héllo ✓\"}";
        var b = "{\"id\":2}";
        var stream = new MemoryStream(LspFraming.Encode(a).Concat(LspFraming.Encode(b)).ToArray());
        Assert.Equal(a, await LspFraming.ReadAsync(stream));
        Assert.Equal(b, await LspFraming.ReadAsync(stream));
        Assert.Null(await LspFraming.ReadAsync(stream));
    }

    [Fact]
    public void Length_counts_utf8_bytes()
    {
        var bytes = LspFraming.Encode("é");
        Assert.StartsWith("Content-Length: 2\r\n\r\n", Encoding.ASCII.GetString(bytes));
    }

    [Fact]
    public async Task Ignores_other_headers()
    {
        var raw = "Content-Type: application/vscode-jsonrpc; charset=utf-8\r\nContent-Length: 2\r\n\r\n{}";
        Assert.Equal("{}", await LspFraming.ReadAsync(new MemoryStream(Encoding.ASCII.GetBytes(raw))));
    }
}

public class TextPositionsTests
{
    [Theory]
    [InlineData("abc\ndef", 0, 0, 0)]
    [InlineData("abc\ndef", 1, 2, 6)]
    [InlineData("abc\r\ndef", 1, 1, 6)]
    [InlineData("abc\rdef", 1, 0, 4)]
    [InlineData("abc\ndef", 0, 99, 3)]   // past the end of a line: clamp to the line end
    [InlineData("abc\ndef", 5, 0, 7)]    // past the last line: end of text
    public void Offset_from_position(string text, int line, int ch, int expected)
    {
        Assert.Equal(expected, TextPositions.OffsetOf(text, line, ch));
    }

    [Theory]
    [InlineData("abc\r\ndef", 6)]
    [InlineData("one\ntwo\nthree", 10)]
    [InlineData("x", 1)]
    public void Position_round_trips(string text, int offset)
    {
        var (line, ch) = TextPositions.PositionOf(text, offset);
        Assert.Equal(offset, TextPositions.OffsetOf(text, line, ch));
    }
}

public class ReviewModelTests
{
    private const string Text = "Thsi is a apple adn i cas see it";

    private static WordIssue Sure(string text, string word, string fix) =>
        new(text.IndexOf(word, StringComparison.Ordinal), word.Length, word, Verdict.Fixed, fix, new[] { fix }, "test");

    private static WordIssue Unsure(string text, string word, params string[] choices) =>
        new(text.IndexOf(word, StringComparison.Ordinal), word.Length, word, Verdict.Choose, null, choices, "test");

    [Fact]
    public void Combines_spelling_and_grammar_in_text_order()
    {
        var model = ReviewModel.Build(Text,
            new[] { Sure(Text, "adn", "and"), Sure(Text, "Thsi", "This"), Unsure(Text, "cas", "can", "car") },
            new[] { new GrammarFinding(Text.IndexOf("a apple"), 1, "Use “an” before a vowel sound.", new[] { "an" }) });

        Assert.Equal(new[] { "Thsi", "a", "adn", "cas" }, model.Items.Select(i => i.Original));
        Assert.Equal(new[] { ReviewKind.Spelling, ReviewKind.Grammar, ReviewKind.Spelling, ReviewKind.Unsure }, model.Items.Select(i => i.Kind));
        Assert.False(model.AllSure);
        Assert.Equal("This is an apple and i can see it", model.Result());
    }

    [Fact]
    public void Choices_and_keep_change_the_result()
    {
        var model = ReviewModel.Build(Text, new[] { Unsure(Text, "cas", "can", "car") }, Array.Empty<GrammarFinding>());
        var item = model.Items.Single();
        item.Selected = 1;
        Assert.Contains("i car see", model.Result());
        item.Selected = -1;
        Assert.Equal(Text, model.Result());
        Assert.Empty(model.ChangeSummary());
    }

    [Fact]
    public void Spelling_wins_where_they_overlap_and_harper_spelling_is_dropped()
    {
        var model = ReviewModel.Build(Text,
            new[] { Sure(Text, "adn", "and") },
            new[]
            {
                new GrammarFinding(Text.IndexOf("adn"), 3, "Did you mean “and”?", new[] { "and" }),
                new GrammarFinding(Text.IndexOf("Thsi"), 4, "Did you mean this?", new[] { "This" }, "SpellCheck"),
            });
        Assert.Single(model.Items);
        Assert.True(model.AllSure);
    }

    [Fact]
    public void Grammar_without_suggestions_keeps_the_text()
    {
        var model = ReviewModel.Build("i see", Array.Empty<WordIssue>(), new[] { new GrammarFinding(0, 1, "Sentence should start with a capital.", Array.Empty<string>()) });
        var item = model.Items.Single();
        Assert.Equal(-1, item.Selected);
        Assert.Equal("i see", model.Result());
    }

    [Fact]
    public void Bad_ranges_are_ignored()
    {
        var model = ReviewModel.Build("abc", Array.Empty<WordIssue>(), new[] { new GrammarFinding(2, 10, "x", new[] { "y" }) });
        Assert.Empty(model.Items);
    }

    [Fact]
    public void Summary_lists_changes()
    {
        var model = ReviewModel.Build(Text, new[] { Sure(Text, "adn", "and") }, Array.Empty<GrammarFinding>());
        Assert.Equal(new[] { "adn → and" }, model.ChangeSummary());
    }
}
