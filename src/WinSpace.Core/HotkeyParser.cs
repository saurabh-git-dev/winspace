namespace WinSpace.Core;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

public readonly record struct Hotkey(HotkeyModifiers Modifiers, uint VirtualKey);

/// <summary>Parses "Ctrl+Alt+S" style text into the values RegisterHotKey expects.</summary>
public static class HotkeyParser
{
    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var modifiers = HotkeyModifiers.None;
        uint? key = null;

        foreach (var raw in text.Split('+'))
        {
            var part = raw.Trim();
            if (part.Length == 0) return false;
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= HotkeyModifiers.Control; continue;
                case "alt": modifiers |= HotkeyModifiers.Alt; continue;
                case "shift": modifiers |= HotkeyModifiers.Shift; continue;
                case "win" or "windows": modifiers |= HotkeyModifiers.Win; continue;
            }

            if (key is not null) return false; // two non-modifier keys
            key = KeyCode(part);
            if (key is null) return false;
        }

        if (key is null || modifiers == HotkeyModifiers.None) return false;
        hotkey = new Hotkey(modifiers, key.Value);
        return true;
    }

    /// <summary>Splits "Ctrl+Alt+Z, Ctrl+Alt+X" into its parts. Each part still needs TryParse.</summary>
    public static IReadOnlyList<string> SplitList(string? text) =>
        (text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static uint? KeyCode(string part)
    {
        var upper = part.ToUpperInvariant();
        if (upper.Length == 1)
        {
            var c = upper[0];
            if (c is >= 'A' and <= 'Z') return c;
            if (c is >= '0' and <= '9') return c;
            if (c is '`' or '~') return 0xC0;
        }

        if (upper.Length is >= 2 and <= 3 && upper[0] == 'F' && int.TryParse(upper[1..], out var f) && f is >= 1 and <= 24)
            return (uint)(0x70 + f - 1);

        return upper switch
        {
            "OEM3" or "BACKQUOTE" or "BACKTICK" or "TILDE" => 0xC0,
            "SPACE" => 0x20,
            "TAB" => 0x09,
            "ENTER" or "RETURN" => 0x0D,
            "PRINTSCREEN" or "PRTSC" => 0x2C,
            "INSERT" => 0x2D,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" => 0x21,
            "PAGEDOWN" => 0x22,
            _ => null,
        };
    }
}
