using WinSpace.Core;

namespace WinSpace.Tests;

public class SmartKeyTests
{
    [Theory]
    //          setting excluded editable caret  textApp  expected
    [InlineData(true,  false, true,  false, false, SmartKeyAction.FixSpelling)] // typing in a text box
    [InlineData(true,  false, false, false, false, SmartKeyAction.Screenshot)]  // desktop, Explorer, a web page
    [InlineData(true,  false, null,  false, false, SmartKeyAction.Screenshot)]  // app says nothing, no caret
    [InlineData(true,  false, null,  true,  false, SmartKeyAction.FixSpelling)] // classic text box with a caret
    [InlineData(true,  false, false, false, true,  SmartKeyAction.FixSpelling)] // VS Code and other listed editors
    [InlineData(true,  true,  true,  true,  true,  SmartKeyAction.Screenshot)]  // terminals, password managers
    [InlineData(false, false, false, false, false, SmartKeyAction.FixSpelling)] // setting off: always fix
    [InlineData(false, true,  false, false, false, SmartKeyAction.FixSpelling)]
    public void Decides_between_fix_and_screenshot(bool setting, bool excluded, bool? editable, bool caret, bool textApp, SmartKeyAction expected)
    {
        Assert.Equal(expected, SmartKey.Decide(setting, excluded, editable, caret, textApp));
    }

    [Fact]
    public void Smart_key_is_on_by_default_and_lists_editors()
    {
        var c = new AppConfig { Spelling = new SpellingConfig { TextApps = null! } }.Normalize();
        Assert.True(c.Spelling.ScreenshotWhenNoText);
        Assert.NotNull(c.Spelling.TextApps);
        Assert.Contains("Code", new SpellingConfig().TextApps);
    }
}
