using WinSpace.Core;

namespace WinSpace.Tests;

public class HotkeyParserTests
{
    [Fact]
    public void Parses_alt_backtick()
    {
        Assert.True(HotkeyParser.TryParse("Alt+`", out var hk));
        Assert.Equal(HotkeyModifiers.Alt, hk.Modifiers);
        Assert.Equal(0xC0u, hk.VirtualKey);
    }

    [Fact]
    public void Parses_ctrl_alt_letter_case_insensitively()
    {
        Assert.True(HotkeyParser.TryParse(" ctrl + ALT + s ", out var hk));
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Alt, hk.Modifiers);
        Assert.Equal((uint)'S', hk.VirtualKey);
    }

    [Theory]
    [InlineData("Win+F1", 0x70u)]
    [InlineData("Shift+F12", 0x7Bu)]
    [InlineData("Ctrl+Space", 0x20u)]
    [InlineData("Alt+Oem3", 0xC0u)]
    [InlineData("Ctrl+5", 0x35u)]
    public void Parses_named_keys(string text, uint expected)
    {
        Assert.True(HotkeyParser.TryParse(text, out var hk));
        Assert.Equal(expected, hk.VirtualKey);
    }

    [Fact]
    public void Splits_a_list_of_keys()
    {
        var parts = HotkeyParser.SplitList(" Ctrl+Alt+Z , Ctrl+Alt+X,, ");
        Assert.Equal(new[] { "Ctrl+Alt+Z", "Ctrl+Alt+X" }, parts);
        Assert.All(parts, p => Assert.True(HotkeyParser.TryParse(p, out _)));
        Assert.Empty(HotkeyParser.SplitList(null));
    }

    [Fact]
    public void Custom_keys_are_kept()
    {
        var config = new AppConfig { Hotkeys = new HotkeyConfig { Screenshot = "Win+F9", FixSpelling = "Ctrl+Alt+Q" } }.Normalize();
        Assert.Equal("Win+F9", config.Hotkeys.Screenshot);
        Assert.Equal("Ctrl+Alt+Q", config.Hotkeys.FixSpelling);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("S")]              // no modifier
    [InlineData("Ctrl+Alt")]       // no key
    [InlineData("Ctrl+A+B")]       // two keys
    [InlineData("Ctrl+Banana")]    // unknown key
    [InlineData("Ctrl++")]         // empty part
    [InlineData("Ctrl+F25")]       // out of range
    public void Rejects_invalid(string? text)
    {
        Assert.False(HotkeyParser.TryParse(text, out _));
    }
}
