namespace WinSpace.Core;

/// <summary>
/// Browser address bars: text boxes full of web addresses and search terms, where spelling help only gets in the way.
/// Recognised by what the browser tells Windows' accessibility interface about the focused box.
/// </summary>
public static class AddressBar
{
    public static bool Is(string? className, string? automationId, string? name)
    {
        // Chrome, Edge, Brave, Opera, Vivaldi (all Chromium): the omnibox's own class.
        if (string.Equals(className, "OmniboxViewViews", StringComparison.Ordinal)) return true;
        // Firefox.
        if (string.Equals(automationId, "urlbar-input", StringComparison.OrdinalIgnoreCase)) return true;
        // Fallback by name, in English ("Address and search bar", "Search or enter address").
        var n = name ?? "";
        return n.Equals("Address and search bar", StringComparison.OrdinalIgnoreCase)
               || n.Equals("Search or enter address", StringComparison.OrdinalIgnoreCase)
               || n.Equals("Address bar", StringComparison.OrdinalIgnoreCase);
    }
}
