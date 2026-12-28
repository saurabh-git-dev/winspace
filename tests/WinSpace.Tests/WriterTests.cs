using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class WriterTests
{
    [Fact]
    public void Prompt_wraps_the_text_in_the_chat_format()
    {
        var p = Writer.Prompt("  hello wrld \n");
        Assert.StartsWith("<|im_start|>system\n", p);
        Assert.Contains("<|im_start|>user\n<text>\nhello wrld\n</text><|im_end|>", p);
        Assert.EndsWith("<|im_start|>assistant\n", p);
    }

    [Theory]
    [InlineData("Hello there.", "Hello there.")]
    [InlineData("<text>\nHello there.\n</text>", "Hello there.")]
    [InlineData("Here is the improved text:\nHello there.", "Hello there.")]
    [InlineData("Improved text: Hello there.", "Hello there.")]
    [InlineData("\"Hello there.\"", "Hello there.")]
    [InlineData("“Hello there.”", "Hello there.")]
    [InlineData("Hello there.<|im_end|>", "Hello there.")]
    public void Clean_removes_the_models_wrapping(string output, string expected)
    {
        Assert.Equal(expected, Writer.Clean(output, "hello ther"));
    }

    [Fact]
    public void Clean_keeps_quotes_when_the_text_was_quoted()
    {
        Assert.Equal("\"Hello there.\"", Writer.Clean("\"Hello there.\"", "\"hello ther\""));
    }

    [Fact]
    public void Clean_keeps_the_texts_own_leading_and_trailing_spacing()
    {
        Assert.Equal("  Hello there.\n\n", Writer.Clean("Hello there.", "  hello ther\n\n"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<text></text>")]
    public void Clean_gives_null_for_nothing(string? output)
    {
        Assert.Null(Writer.Clean(output, "hello"));
    }

    [Fact]
    public void Clean_refuses_an_answer_far_longer_than_the_text()
    {
        Assert.Null(Writer.Clean(new string('x', 400), "short text"));
    }

    [Fact]
    public void Multiline_rewrites_keep_their_lines()
    {
        Assert.Equal("Line one.\n\nLine two.", Writer.Clean("Line one.\n\nLine two.", "line one\n\nline two"));
    }

    [Fact]
    public void Blank_lines_between_paragraphs_come_back()
    {
        const string text = "Hey team, quick updaet.\n\nThe build is pasing.";
        Assert.Equal("Hey team, quick update.\n\nThe build is passing.", Writer.Clean("Hey team, quick update.\nThe build is passing.", text));
    }

    [Fact]
    public void Line_breaks_are_left_alone_when_they_dont_line_up_with_paragraphs()
    {
        const string text = "One.\n\nTwo.\n\nThree.";
        Assert.Equal("One. Two.\nThree.", Writer.Clean("One. Two.\nThree.", text));
    }

    [Fact]
    public void Windows_line_endings_are_kept()
    {
        Assert.Equal("Line one.\r\n\r\nLine two.", Writer.Clean("Line one.\nLine two.", "line one\r\n\r\nline two"));
    }

    [Theory]
    [InlineData(0, 48)]
    [InlineData(100, 98)]
    [InlineData(100_000, 1200)]
    public void Room_to_write_grows_with_the_text(int length, int expected)
    {
        Assert.Equal(expected, Writer.MaxTokens(new string('a', length)));
    }

    [Fact]
    public void The_model_file_is_pinned()
    {
        Assert.Equal(64, Writer.ModelSha256.Length);
        Assert.EndsWith(Writer.ModelFile, Writer.ModelUrl);
        Assert.StartsWith("https://huggingface.co/Qwen/", Writer.ModelUrl);
        Assert.Equal("1.1 GB", Writer.SizeText);
    }
}

public class WordDiffTests
{
    private static string Show(string a, string b) => string.Concat(WordDiff.Compute(a, b).Select(p => p.Kind switch
    {
        DiffKind.Removed => $"[-{p.Text}]",
        DiffKind.Added => $"[+{p.Text}]",
        _ => p.Text,
    }));

    [Fact]
    public void Same_text_has_no_changes()
    {
        var parts = WordDiff.Compute("a b c", "a b c");
        Assert.Single(parts);
        Assert.Equal(DiffKind.Same, parts[0].Kind);
    }

    [Fact]
    public void A_changed_word_shows_as_removed_then_added()
    {
        Assert.Equal("He [-go][+goes] home.", Show("He go home.", "He goes home."));
    }

    [Fact]
    public void Added_and_removed_words()
    {
        Assert.Equal("I [-really ]like it[+ a lot].", Show("I really like it.", "I like it a lot."));
    }

    [Fact]
    public void Putting_the_parts_back_gives_each_side()
    {
        const string a = "Hey team, i wanted to give a quick updaet.\n\nThe build is pasing.";
        const string b = "Hi team, I wanted to give a quick update.\n\nThe build is passing now.";
        var parts = WordDiff.Compute(a, b);
        Assert.Equal(a, string.Concat(parts.Where(p => p.Kind != DiffKind.Added).Select(p => p.Text)));
        Assert.Equal(b, string.Concat(parts.Where(p => p.Kind != DiffKind.Removed).Select(p => p.Text)));
    }

    [Fact]
    public void Very_long_texts_show_as_one_replacement()
    {
        var a = string.Join(" ", Enumerable.Repeat("word", 800));
        var b = string.Join(" ", Enumerable.Repeat("other", 800));
        var parts = WordDiff.Compute(a, b);
        Assert.Equal(new[] { DiffKind.Removed, DiffKind.Added }, parts.Select(p => p.Kind));
    }
}

public class ReviewRewriteTests
{
    [Fact]
    public void A_rewrite_replaces_the_whole_text()
    {
        var model = new ReviewModel("teh cat", new[] { new ReviewItem(0, 3, "teh", ReviewKind.Spelling, "Spelling", new[] { "the" }) });
        Assert.Equal("the cat", model.Result());
        model.Rewrite = "The cat sat.";
        Assert.Equal("The cat sat.", model.Result());
        Assert.Equal("the cat", model.Fixed());
        Assert.Equal(new[] { new TextEdit(0, 7, "The cat sat.") }, model.Edits());
        Assert.Equal(new[] { "Improved" }, model.ChangeSummary());
        model.Rewrite = null;
        Assert.Equal(new[] { new TextEdit(0, 3, "the") }, model.Edits());
    }

    [Fact]
    public void A_rewrite_goes_onto_the_copied_text_too()
    {
        var model = new ReviewModel("hi\nthere", Array.Empty<ReviewItem>()) { Rewrite = "Hi there." };
        Assert.Equal("Hi there.", Badge.Rebase(model.Text, "hi\n\nthere", model.Edits()));
    }

    [Fact]
    public void Improve_is_on_by_default_and_keeps_the_model_ten_minutes()
    {
        Assert.True(new SpellingConfig().Improve);
        Assert.Equal(10, new SpellingConfig().ImproveKeepMinutes);
    }

    [Theory]
    [InlineData(1, 1.0)]
    [InlineData(10, 10.0)]
    [InlineData(60, 60.0)]
    [InlineData(100_000, 1440.0)]
    public void Keep_loaded_minutes(int minutes, double expected)
    {
        Assert.Equal(TimeSpan.FromMinutes(expected), Writer.KeepLoaded(minutes));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Zero_or_less_keeps_it_loaded_always(int minutes)
    {
        Assert.Null(Writer.KeepLoaded(minutes));
    }

    [Theory]
    [InlineData(0, "Always")]
    [InlineData(1, "1 minute")]
    [InlineData(10, "10 minutes")]
    [InlineData(60, "1 hour")]
    [InlineData(120, "2 hours")]
    [InlineData(90, "90 minutes")]
    public void Keep_labels(int minutes, string label)
    {
        Assert.Equal(label, Writer.KeepLabel(minutes));
    }

    [Fact]
    public void Keep_choices_end_with_always()
    {
        Assert.Equal(new[] { 1, 10, 60, 0 }, Writer.KeepChoices);
    }

    [Fact]
    public void Keep_minutes_survive_a_save()
    {
        var c = new AppConfig();
        c.Spelling.ImproveKeepMinutes = 0;
        c.Spelling.Improve = false;
        var back = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(System.Text.Json.JsonSerializer.Serialize(c, ConfigStore.Options), ConfigStore.Options)!;
        Assert.Equal(0, back.Spelling.ImproveKeepMinutes);
        Assert.False(back.Spelling.Improve);
    }
}
