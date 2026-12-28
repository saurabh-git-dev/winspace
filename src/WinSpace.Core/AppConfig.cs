namespace WinSpace.Core;

public enum ItemKind
{
    Project,
    Folder,
    App,
    Url,
}

/// <summary>Something the user can open from the quick bar or the panel.</summary>
public sealed class LaunchItem
{
    public string Name { get; set; } = "";
    public ItemKind Kind { get; set; }

    /// <summary>Folder, exe or URL. Environment variables such as %LOCALAPPDATA% are expanded.</summary>
    public string Path { get; set; } = "";

    public string? Arguments { get; set; }

    /// <summary>Process name used for the "running" dot. Defaults to the exe file name.</summary>
    public string? ProcessName { get; set; }

    /// <summary>Start apps minimised (in the background).</summary>
    public bool StartMinimized { get; set; } = true;

    /// <summary>Also show this item on the quick bar.</summary>
    public bool OnQuickBar { get; set; }

    /// <summary>Items with the same group are shown together as one row of icons, e.g. "Terminals".</summary>
    public string? Group { get; set; }

    /// <summary>Always open a new window instead of switching to the running one (terminals).</summary>
    public bool NewWindow { get; set; }

    /// <summary>
    /// Folders: open as a code project in VS Code even without a .git. Git repositories open as code anyway.
    /// </summary>
    public bool Code { get; set; }
}

public sealed class ClockConfig
{
    public string Label { get; set; } = "";

    /// <summary>"Local", a Windows id ("India Standard Time") or an IANA id ("Asia/Tokyo").</summary>
    public string TimeZoneId { get; set; } = "Local";

    /// <summary>Show this clock on the quick bar. Not set on any clock: the first one that isn't local time.</summary>
    public bool? OnQuickBar { get; set; }
}

public sealed class SearchConfig
{
    /// <summary>Also search files and folders anywhere, using Windows' search index.</summary>
    public bool Files { get; set; } = true;

    /// <summary>
    /// More folders to search files in, besides your user folders (Desktop, Documents, Downloads…) and your
    /// saved projects and folders. They must also be in Windows' search index.
    /// </summary>
    public List<string> Folders { get; set; } = new();

    /// <summary>
    /// WinSpace's own index of the other drives (not the Windows drive), which Windows' search index usually skips.
    /// Folders listed in <see cref="Folders"/> are always in it.
    /// </summary>
    public bool OwnIndex { get; set; } = true;
}

public sealed class WindowsState
{
    /// <summary>Pinned quick bar: stays on top, doesn't hide after you use it, keeps its spot.</summary>
    public bool QuickBarPinned { get; set; }
    public ScreenPoint? QuickBarAt { get; set; }

    /// <summary>Pinned panel: stays on top of other windows instead of dropping to the desktop.</summary>
    public bool PanelPinned { get; set; }
    public ScreenPoint? PanelAt { get; set; }
}

/// <summary>A window's top-left corner in screen pixels.</summary>
public sealed record ScreenPoint(int X, int Y);

public static class Placement
{
    /// <summary>
    /// Keeps a saved window position on screen: if its top-left isn't on any monitor's work area
    /// (a monitor was unplugged), it moves onto the nearest one; it is also pulled in so the window fits.
    /// Work areas are (left, top, right, bottom).
    /// </summary>
    public static ScreenPoint Fit(ScreenPoint at, int width, int height, IReadOnlyList<(int L, int T, int R, int B)> workAreas)
    {
        if (workAreas.Count == 0) return at;
        var area = workAreas.FirstOrDefault(a => at.X >= a.L && at.X < a.R && at.Y >= a.T && at.Y < a.B);
        if (area == default)
            area = workAreas.OrderBy(a => Distance(at, a)).First();
        var x = Math.Clamp(at.X, area.L, Math.Max(area.L, area.R - width));
        var y = Math.Clamp(at.Y, area.T, Math.Max(area.T, area.B - height));
        return new ScreenPoint(x, y);
    }

    private static long Distance(ScreenPoint p, (int L, int T, int R, int B) a)
    {
        long dx = p.X < a.L ? a.L - p.X : p.X >= a.R ? p.X - a.R + 1 : 0;
        long dy = p.Y < a.T ? a.T - p.Y : p.Y >= a.B ? p.Y - a.B + 1 : 0;
        return dx * dx + dy * dy;
    }
}

public static class QuickBarClocks
{
    /// <summary>
    /// Which clocks the quick bar shows, by index. If any clock has the switch set, the ones switched on;
    /// otherwise the first clock that isn't local time (local is already on the taskbar), or the first clock.
    /// </summary>
    public static IReadOnlyList<int> Pick(IReadOnlyList<ClockConfig> clocks, Func<ClockConfig, bool> isLocal)
    {
        if (clocks.Any(c => c.OnQuickBar.HasValue))
            return Enumerable.Range(0, clocks.Count).Where(i => clocks[i].OnQuickBar == true).ToList();
        for (var i = 0; i < clocks.Count; i++)
            if (!isLocal(clocks[i])) return new[] { i };
        return clocks.Count > 0 ? new[] { 0 } : Array.Empty<int>();
    }

    /// <summary>Turns the switch for one clock on or off, fixing the others to what they show now so nothing else moves.</summary>
    public static void Set(IList<ClockConfig> clocks, int index, bool on, Func<ClockConfig, bool> isLocal)
    {
        var shown = Pick(clocks.ToList(), isLocal);
        for (var i = 0; i < clocks.Count; i++) clocks[i].OnQuickBar = shown.Contains(i);
        clocks[index].OnQuickBar = on;
    }
}

public sealed class HotkeyConfig
{
    public string QuickBar { get; set; } = "Alt+`";
    /// <summary>One or more keys, separated by commas.</summary>
    public string Screenshot { get; set; } = DefaultScreenshot;
    public string FixSpelling { get; set; } = DefaultFixSpelling;

    /// <summary>Starts a screen recording; pressed again while recording, stops it.</summary>
    public string Record { get; set; } = DefaultRecord;

    public const string DefaultScreenshot = "Ctrl+Alt+Z";
    public const string DefaultRecord = "Ctrl+Alt+X";

    /// <summary>Earlier versions' defaults, moved on to the current ones when a settings file still has them.</summary>
    public const string OldScreenshot = "Ctrl+Alt+Z, Ctrl+Alt+X";
    public const string OldRecord = "Ctrl+Alt+R";
    public const string DefaultFixSpelling = "Ctrl+Shift+Z";

    /// <summary>Double-tap a key to open the quick bar: "Ctrl", "LeftAlt", "Shift" or "Off".</summary>
    public string DoubleTap { get; set; } = "Ctrl";
}

public sealed class SpellingConfig
{
    /// <summary>
    /// The whole feature: off means no hover, no badge, no fix key, no grammar helper and no writing model.
    /// The settings below are kept for when it comes back on.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Hover suggestions are on (needs the feature on).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HoverOn => Enabled && HoverCheck;

    /// <summary>The text-box badge is on (needs the feature on).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool BadgeOn => Enabled && Badge;

    /// <summary>Grammar checks run (needs the feature on).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool GrammarOn => Enabled && Grammar;

    /// <summary>Improve writing is available (needs the feature on).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ImproveOn => Enabled && Improve;

    /// <summary>Language tag for the Windows spell checker, e.g. "en-US" or "en-GB".</summary>
    public string Language { get; set; } = "en-US";

    /// <summary>Your own fixes, applied before the spell checker. Case of the typed word is kept.</summary>
    public Dictionary<string, string> Typos { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["teh"] = "the",
        ["adn"] = "and",
        ["taht"] = "that",
        ["wiht"] = "with",
        ["recieve"] = "receive",
        ["becuase"] = "because",
        ["seperate"] = "separate",
        ["definately"] = "definitely",
    };

    /// <summary>Your personal dictionary: words that are never changed (names, tech words).</summary>
    public List<string> NeverChange { get; set; } = new();

    /// <summary>A small counter on the text box you are typing in; click it to review the whole box.</summary>
    public bool Badge { get; set; } = true;

    /// <summary>Where you dragged the badge, per app (process name).</summary>
    public Dictionary<string, BadgeOffset> BadgeOffsets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Grammar checks with Harper (offline) when you fix a selection.</summary>
    public bool Grammar { get; set; } = true;

    /// <summary>An Improve button on the review card that rewrites the text with a small model on this PC.</summary>
    public bool Improve { get; set; } = true;

    /// <summary>Minutes the writing model stays in memory after its last use; 0 = always (loaded soon after WinSpace starts).</summary>
    public int ImproveKeepMinutes { get; set; } = 10;

    /// <summary>The fix-spelling key takes a screenshot when you are not in a text field.</summary>
    public bool ScreenshotWhenNoText { get; set; } = true;

    /// <summary>Apps that count as "in a text field" even when they don't say so (process names).</summary>
    public List<string> TextApps { get; set; } = new() { "Code", "Cursor", "Obsidian", "Notion" };

    /// <summary>Rest the mouse on a misspelled word in the field you are typing in to see fixes.</summary>
    public bool HoverCheck { get; set; } = true;

    /// <summary>How long the mouse must rest before the hover check looks at the word.</summary>
    public int HoverDelayMs { get; set; } = 700;

    /// <summary>Process names where the fix hotkey does nothing (terminals use Ctrl+C to stop programs).</summary>
    public List<string> ExcludedApps { get; set; } = new()
    {
        "WindowsTerminal", "cmd", "powershell", "pwsh", "conhost", "OpenConsole", "mintty", "KeePassXC", "KeePass",
    };
}

public sealed class ScreenshotConfig
{
    public int Width { get; set; } = 800;
    public int Height { get; set; } = 450;
    public string SaveFolder { get; set; } = ScreenshotStore.DefaultFolder;
    public bool CopyToClipboard { get; set; } = true;

    /// <summary>After a screenshot, a small card drops in at the top of the screen to edit, copy or find it.</summary>
    public bool ShowChip { get; set; } = true;

    /// <summary>Screenshots older than this many days are deleted. 0 keeps them forever.</summary>
    public int KeepDays { get; set; } = 7;
}

public sealed class AppConfig
{
    public HotkeyConfig Hotkeys { get; set; } = new();
    public ScreenshotConfig Screenshot { get; set; } = new();
    public RecordingConfig Recording { get; set; } = new();
    public SpellingConfig Spelling { get; set; } = new();
    public SearchConfig Search { get; set; } = new();
    /// <summary>Pins and positions of the quick bar and panel, saved as you change them.</summary>
    public WindowsState Windows { get; set; } = new();
    public AppearanceConfig Appearance { get; set; } = new();
    public bool Use24HourClock { get; set; } = true;
    public bool ShowPanelOnDesktop { get; set; } = true;

    /// <summary>Projects and Folders buttons on the quick bar, each opening a menu with all of them.</summary>
    public bool QuickBarMenus { get; set; } = true;
    public List<ClockConfig> Clocks { get; set; } = new();
    public List<LaunchItem> Items { get; set; } = new();

    /// <summary>Replaces nulls left by a hand-edited file with defaults.</summary>
    public AppConfig Normalize()
    {
        Hotkeys ??= new HotkeyConfig();
        Hotkeys.QuickBar = string.IsNullOrWhiteSpace(Hotkeys.QuickBar) ? "Alt+`" : Hotkeys.QuickBar;
        // Empty, or an earlier version's default: use the current default.
        if (string.IsNullOrWhiteSpace(Hotkeys.Screenshot) || Hotkeys.Screenshot.Trim() is "Ctrl+Alt+S" or HotkeyConfig.OldScreenshot)
            Hotkeys.Screenshot = HotkeyConfig.DefaultScreenshot;
        // Ctrl+Alt+X moved from screenshots to recording: move an untouched old record key with it.
        if (Hotkeys.Record?.Trim() == HotkeyConfig.OldRecord && Hotkeys.Screenshot == HotkeyConfig.DefaultScreenshot)
            Hotkeys.Record = HotkeyConfig.DefaultRecord;
        if (string.IsNullOrWhiteSpace(Hotkeys.FixSpelling) || Hotkeys.FixSpelling.Trim() == "Ctrl+Alt+F")
            Hotkeys.FixSpelling = HotkeyConfig.DefaultFixSpelling;
        if (!DoubleTapDetector.IsValidSetting(Hotkeys.DoubleTap)) Hotkeys.DoubleTap = "Ctrl";
        Spelling ??= new SpellingConfig();
        Spelling.Language = string.IsNullOrWhiteSpace(Spelling.Language) ? "en-US" : Spelling.Language.Trim();
        Spelling.Typos ??= new();
        Spelling.ExcludedApps ??= new();
        Spelling.NeverChange ??= new();
        Spelling.TextApps ??= new();
        Spelling.BadgeOffsets = new Dictionary<string, BadgeOffset>(
            (Spelling.BadgeOffsets ?? new()).Where(kv => kv.Value is not null), StringComparer.OrdinalIgnoreCase);
        Spelling.HoverDelayMs = Math.Clamp(Spelling.HoverDelayMs, 250, 5000);
        Appearance = (Appearance ?? new AppearanceConfig()).Normalize();
        Screenshot ??= new ScreenshotConfig();
        if (Screenshot.Width < CaptureMath.MinSize) Screenshot.Width = 800;
        if (Screenshot.Height < CaptureMath.MinSize) Screenshot.Height = 450;
        // Empty, or the first version's default folder (which was never cleaned): use the temporary folder.
        if (string.IsNullOrWhiteSpace(Screenshot.SaveFolder) ||
            string.Equals(Screenshot.SaveFolder.Trim(), ScreenshotStore.OldDefaultFolder, StringComparison.OrdinalIgnoreCase))
            Screenshot.SaveFolder = ScreenshotStore.DefaultFolder;
        if (Screenshot.KeepDays < 0) Screenshot.KeepDays = 0;
        if (string.IsNullOrWhiteSpace(Hotkeys.Record)) Hotkeys.Record = HotkeyConfig.DefaultRecord;
        Recording ??= new RecordingConfig();
        if (string.IsNullOrWhiteSpace(Recording.SaveFolder)) Recording.SaveFolder = RecordingMath.DefaultFolder;
        Recording.Fps = RecordingMath.ClampFps(Recording.Fps);
        if (Recording.KeepDays < 0) Recording.KeepDays = 0;
        Clocks = (Clocks ?? new()).Where(c => c is not null).ToList();
        Items = (Items ?? new()).Where(i => i is not null && !string.IsNullOrWhiteSpace(i.Path)).ToList();
        foreach (var item in Items)
        {
            if (string.IsNullOrWhiteSpace(item.Name))
                item.Name = System.IO.Path.GetFileNameWithoutExtension(item.Path.TrimEnd('\\', '/'));
            // Projects are folders now: a git repository opens as code by itself. One that isn't a repository
            // keeps opening as code through its Code switch, so nothing saved changes how it opens.
            if (item.Kind == ItemKind.Project)
            {
                item.Kind = ItemKind.Folder;
                if (!Projects.IsRepo(item.Path, System.IO.Directory.Exists, System.IO.File.Exists)) item.Code = true;
            }
        }
        return this;
    }
}
