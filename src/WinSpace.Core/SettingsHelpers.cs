using System.Text.Json;

namespace WinSpace.Core;

/// <summary>Turns key presses into the "Ctrl+Alt+Z" text that <see cref="HotkeyParser"/> reads.</summary>
public static class HotkeyText
{
    /// <summary>The name HotkeyParser understands for a Windows virtual-key code, or null for keys it can't use.</summary>
    public static string? KeyName(int vk) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),            // A–Z
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),            // 0–9
        >= 0x70 and <= 0x87 => $"F{vk - 0x70 + 1}",              // F1–F24
        0xC0 => "`",
        0x20 => "Space",
        0x0D => "Enter",
        0x2C => "PrintScreen",
        0x2D => "Insert",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PageUp",
        0x22 => "PageDown",
        _ => null,
    };

    public static string Format(bool ctrl, bool alt, bool shift, bool win, string key)
    {
        var parts = new List<string>();
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        parts.Add(key);
        return string.Join("+", parts);
    }
}

/// <summary>The "one per line" text boxes in the settings window.</summary>
public static class LineLists
{
    public static List<string> ParseWords(string? text) =>
        (text ?? "").Split('\n')
            .Select(l => l.Trim().TrimEnd('\r').Trim())
            .Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static string FormatWords(IEnumerable<string> words) => string.Join(Environment.NewLine, words);

    private static readonly string[] Arrows = { "->", "→", "=>", "=" };

    /// <summary>"teh -> the" lines into a dictionary. Lines it can't read are listed in <paramref name="bad"/>.</summary>
    public static Dictionary<string, string> ParseTypos(string? text, out List<string> bad)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bad = new List<string>();
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var arrow = Arrows.Select(a => (a, i: line.IndexOf(a, StringComparison.Ordinal))).Where(x => x.i > 0).OrderBy(x => x.i).FirstOrDefault();
            if (arrow.a is null)
            {
                bad.Add(line);
                continue;
            }
            var from = line[..arrow.i].Trim();
            var to = line[(arrow.i + arrow.a.Length)..].Trim();
            if (from.Length == 0 || to.Length == 0)
            {
                bad.Add(line);
                continue;
            }
            map[from] = to;
        }
        return map;
    }

    public static string FormatTypos(IReadOnlyDictionary<string, string> typos) =>
        string.Join(Environment.NewLine, typos.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => $"{kv.Key} -> {kv.Value}"));
}

/// <summary>Checks settings before they are saved, in words a person can act on.</summary>
public static class SettingsValidator
{
    public static IReadOnlyList<string> Validate(AppConfig c)
    {
        var problems = new List<string>();
        var used = new Dictionary<Hotkey, string>();

        void Key(string? text, string what, bool optional = false)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                if (!optional) problems.Add($"{what}: set a shortcut.");
                return;
            }
            if (!HotkeyParser.TryParse(text, out var hk))
            {
                problems.Add($"{what}: “{text}” isn't a shortcut WinSpace can use. Use Ctrl, Alt, Shift or Win with a letter, number or F-key.");
                return;
            }
            if (used.TryGetValue(hk, out var other)) problems.Add($"{what} and {other} both use {text}.");
            else used[hk] = what;
        }

        Key(c.Hotkeys.QuickBar, "Quick bar");
        var shots = HotkeyParser.SplitList(c.Hotkeys.Screenshot);
        if (shots.Count == 0) problems.Add("Screenshot: set at least one shortcut.");
        foreach (var s in shots) Key(s, "Screenshot");
        var fixes = HotkeyParser.SplitList(c.Hotkeys.FixSpelling);
        if (fixes.Count == 0) problems.Add("Fix spelling: set a shortcut.");
        foreach (var f in fixes) Key(f, "Fix spelling");
        if (!DoubleTapDetector.IsValidSetting(c.Hotkeys.DoubleTap)) problems.Add("Double tap: pick Ctrl, Left Alt, Shift or Off.");

        for (var i = 0; i < c.Clocks.Count; i++)
        {
            var clock = c.Clocks[i];
            var name = string.IsNullOrWhiteSpace(clock.Label) ? $"Clock {i + 1}" : clock.Label;
            if (!ClockFormatter.IsKnown(clock.TimeZoneId)) problems.Add($"{name}: unknown time zone “{clock.TimeZoneId}”.");
        }

        for (var i = 0; i < c.Items.Count; i++)
        {
            var item = c.Items[i];
            var name = string.IsNullOrWhiteSpace(item.Name) ? $"Item {i + 1}" : item.Name;
            if (string.IsNullOrWhiteSpace(item.Path)) problems.Add($"{name}: choose a path{(item.Kind == ItemKind.Url ? " (web address)" : "")}.");
        }

        if (c.Screenshot.Width < CaptureMath.MinSize || c.Screenshot.Height < CaptureMath.MinSize)
            problems.Add($"Screenshot size: at least {CaptureMath.MinSize} × {CaptureMath.MinSize}.");
        if (string.IsNullOrWhiteSpace(c.Screenshot.SaveFolder)) problems.Add("Screenshot folder: choose a folder.");
        return problems;
    }
}

public static class ConfigCopy
{
    /// <summary>A deep copy to edit in the settings window, so Cancel leaves the running settings untouched.</summary>
    public static AppConfig Clone(AppConfig config) =>
        JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(config, ConfigStore.Options), ConfigStore.Options)!.Normalize();

    /// <summary>
    /// Before the settings window saves its copy: keep what WinSpace saved by itself while the window was open
    /// (badge positions dragged, words added to the dictionary), so Save doesn't wipe them.
    /// <paramref name="opened"/> is the settings as they were when the window opened, <paramref name="live"/> as they are now.
    /// </summary>
    public static void KeepChangesMadeMeanwhile(AppConfig edited, AppConfig opened, AppConfig live)
    {
        // Pins and window positions aren't edited in the Settings window: always keep the live ones.
        edited.Windows = new WindowsState
        {
            QuickBarPinned = live.Windows.QuickBarPinned,
            QuickBarAt = live.Windows.QuickBarAt,
            PanelPinned = live.Windows.PanelPinned,
            PanelAt = live.Windows.PanelAt,
        };
        foreach (var (app, offset) in live.Spelling.BadgeOffsets)
        {
            var before = opened.Spelling.BadgeOffsets.TryGetValue(app, out var o) ? o : null;
            if (before is null || before.X != offset.X || before.Y != offset.Y)
                edited.Spelling.BadgeOffsets[app] = new BadgeOffset { X = offset.X, Y = offset.Y };
        }
        foreach (var word in live.Spelling.NeverChange)
        {
            if (!opened.Spelling.NeverChange.Contains(word, StringComparer.OrdinalIgnoreCase) &&
                !edited.Spelling.NeverChange.Contains(word, StringComparer.OrdinalIgnoreCase))
                edited.Spelling.NeverChange.Add(word);
        }
    }
}
