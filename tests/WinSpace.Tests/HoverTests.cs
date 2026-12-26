using WinSpace.Core;

namespace WinSpace.Tests;

public class HoverTests
{
    [Fact]
    public void Fires_once_after_the_mouse_rests()
    {
        var t = new HoverTracker(700);
        Assert.False(t.Update(100, 100, 0));
        Assert.False(t.Update(101, 99, 400));   // tiny jitter still counts as resting
        Assert.True(t.Update(102, 100, 700));
        Assert.False(t.Update(102, 100, 1500)); // only once per rest
    }

    [Fact]
    public void Moving_restarts_the_wait()
    {
        var t = new HoverTracker(700);
        t.Update(100, 100, 0);
        Assert.False(t.Update(150, 100, 650));  // moved: timer restarts at 650
        Assert.False(t.Update(150, 100, 1300));
        Assert.True(t.Update(150, 100, 1350));
    }

    [Fact]
    public void Can_fire_again_after_moving_away_and_back()
    {
        var t = new HoverTracker(500);
        t.Update(10, 10, 0);
        Assert.True(t.Update(10, 10, 500));
        t.Update(300, 300, 600);
        t.Update(10, 10, 700);
        Assert.True(t.Update(10, 10, 1200));
    }

    [Fact]
    public void Reset_needs_a_fresh_rest()
    {
        var t = new HoverTracker(500);
        t.Update(10, 10, 0);
        t.Reset();
        Assert.False(t.Update(10, 10, 600)); // starts the wait again
        Assert.True(t.Update(10, 10, 1100));
    }

    [Theory]
    [InlineData("speling ", "speling", 0, 1)]
    [InlineData("(teh)", "teh", 1, 1)]
    [InlineData("word.", "word", 0, 1)]
    [InlineData("don't ", "don't", 0, 1)]
    [InlineData("\"Thier\", ", "Thier", 1, 3)]
    public void Finds_the_word_in_what_the_app_reports(string raw, string word, int lead, int trail)
    {
        Assert.Equal(word, HoverText.CoreWord(raw, out var l, out var t));
        Assert.Equal(lead, l);
        Assert.Equal(trail, t);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a ")]
    [InlineData("hello world")]
    [InlineData("v2beta")]
    [InlineData("foo-bar")]
    [InlineData("123")]
    public void Rejects_things_that_are_not_one_word(string? raw)
    {
        Assert.Null(HoverText.CoreWord(raw, out _, out _));
    }

    [Fact]
    public void Near_checks_a_grown_rectangle()
    {
        Assert.True(HoverText.IsNear(10, 10, 50, 30, 55, 20, 6));
        Assert.False(HoverText.IsNear(10, 10, 50, 30, 60, 20, 6));
        Assert.True(HoverText.IsNear(10, 10, 50, 30, 30, 5, 6));
    }

    [Fact]
    public void Hover_settings_are_clamped()
    {
        var c = new AppConfig { Spelling = new SpellingConfig { HoverDelayMs = 10 } }.Normalize();
        Assert.Equal(250, c.Spelling.HoverDelayMs);
        Assert.True(c.Spelling.HoverCheck);
    }
}
