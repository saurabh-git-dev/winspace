namespace WinSpace.Core;

public enum SmartKeyAction { FixSpelling, Screenshot }

/// <summary>What the fix-spelling key does: fix text when you are in a text field, otherwise take a screenshot.</summary>
public static class SmartKey
{
    /// <param name="screenshotWhenNoText">The setting; when off the key always fixes spelling.</param>
    /// <param name="excludedApp">Terminals and password managers, where the spelling fix is off.</param>
    /// <param name="editableFocus">From the accessibility interface: true / false, or null when the app doesn't say.</param>
    /// <param name="hasCaret">The app reports a blinking text cursor (classic Windows text boxes).</param>
    /// <param name="knownTextApp">Listed in spelling.textApps (editors that don't report their text fields).</param>
    public static SmartKeyAction Decide(bool screenshotWhenNoText, bool excludedApp, bool? editableFocus, bool hasCaret, bool knownTextApp)
    {
        if (!screenshotWhenNoText) return SmartKeyAction.FixSpelling;
        if (excludedApp) return SmartKeyAction.Screenshot;
        if (editableFocus == true || hasCaret || knownTextApp) return SmartKeyAction.FixSpelling;
        return SmartKeyAction.Screenshot;
    }
}
