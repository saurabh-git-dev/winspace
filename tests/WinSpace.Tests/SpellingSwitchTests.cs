using System.Text.Json;
using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

/// <summary>One switch turns the whole spelling and grammar feature off, keeping its settings for later.</summary>
public class SpellingSwitchTests
{
    [Fact]
    public void On_by_default_with_every_part_on()
    {
        var s = new SpellingConfig();
        Assert.True(s.Enabled);
        Assert.True(s.HoverOn);
        Assert.True(s.BadgeOn);
        Assert.True(s.GrammarOn);
        Assert.True(s.ImproveOn);
    }

    [Fact]
    public void Off_turns_every_part_off_but_keeps_their_settings()
    {
        var s = new SpellingConfig { Enabled = false };
        Assert.False(s.HoverOn);
        Assert.False(s.BadgeOn);
        Assert.False(s.GrammarOn);
        Assert.False(s.ImproveOn);
        Assert.True(s.HoverCheck);
        Assert.True(s.Badge);
        Assert.True(s.Grammar);
        Assert.True(s.Improve);
    }

    [Fact]
    public void A_part_can_still_be_off_on_its_own()
    {
        var s = new SpellingConfig { Badge = false, Improve = false };
        Assert.True(s.HoverOn);
        Assert.False(s.BadgeOn);
        Assert.True(s.GrammarOn);
        Assert.False(s.ImproveOn);
    }

    [Fact]
    public void The_switch_is_saved_and_the_derived_flags_are_not()
    {
        var c = new AppConfig();
        c.Spelling.Enabled = false;
        var json = JsonSerializer.Serialize(c, ConfigStore.Options);
        Assert.DoesNotContain("hoverOn", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("badgeOn", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("grammarOn", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("improveOn", json, StringComparison.OrdinalIgnoreCase);
        var back = JsonSerializer.Deserialize<AppConfig>(json, ConfigStore.Options)!;
        Assert.False(back.Spelling.Enabled);
    }

    [Fact]
    public void Old_settings_without_the_switch_stay_on()
    {
        var back = JsonSerializer.Deserialize<AppConfig>("""{ "spelling": { "badge": false } }""", ConfigStore.Options)!;
        Assert.True(back.Spelling.Enabled);
        Assert.False(back.Spelling.BadgeOn);
    }
}
