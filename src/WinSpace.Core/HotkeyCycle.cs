namespace WinSpace.Core;

public enum HotkeyStep
{
    /// <summary>Show (or focus) the quick bar.</summary>
    ShowBar,
    /// <summary>Bring the panel to the front.</summary>
    ShowPanel,
    /// <summary>Send the panel back to the desktop.</summary>
    PanelBack,
}

/// <summary>
/// What the quick bar key does next: bar, then panel, then back. A pinned bar is always on screen,
/// so it only counts as "open" while you're actually in it; otherwise the key focuses it first.
/// </summary>
public static class HotkeyCycle
{
    public static HotkeyStep Next(bool barVisible, bool barPinned, bool barActive, bool panelInFront)
    {
        if (barVisible && (!barPinned || barActive)) return HotkeyStep.ShowPanel;
        if (panelInFront) return HotkeyStep.PanelBack;
        return HotkeyStep.ShowBar;
    }
}
