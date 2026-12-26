using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class AddressBarTests
{
    [Theory]
    [InlineData("OmniboxViewViews", "", "Address and search bar", true)] // Chrome / Edge
    [InlineData("OmniboxViewViews", "", "Barre d'adresse", true)]        // any language: the class decides
    [InlineData("", "urlbar-input", "Search or enter address", true)]  // Firefox
    [InlineData("", "", "Address and search bar", true)]
    [InlineData("", "", "Message #general", false)]                   // a chat box
    [InlineData("RichEditD2DPT", "", "Text editor", false)]           // Notepad
    [InlineData(null, null, null, false)]
    public void Recognises_browser_address_bars(string? cls, string? id, string? name, bool expected)
    {
        Assert.Equal(expected, AddressBar.Is(cls, id, name));
    }
}
