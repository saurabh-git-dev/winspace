using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WinSpace.Core;
using Forms = System.Windows.Forms;

namespace WinSpace;

/// <summary>Owns the config, the tiles, the windows, the tray icon and the hotkeys.</summary>
public sealed class AppController : Observable, IDisposable
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private QuickBarWindow? _quick;
    private PanelWindow? _panel;
    private GitWatcher? _gitWatcher;
    private HotkeyManager? _hotkeys;
    private DoubleTapWatcher? _doubleTap;
    private Forms.NotifyIcon? _tray;
    private FileSystemWatcher? _watcher;
    private DispatcherTimer? _reloadDebounce;
    private string? _vsCode;
    private SpellFixer? _spell;
    private HoverSpellWatcher? _hover;
    private FieldBadgeWatcher? _badge;
    private ClockViewModel? _quickClock;
    private int _tick;

    public string ConfigPath { get; } = ConfigStore.DefaultPath;
    public AppConfig Config { get; private set; } = new();

    public ObservableCollection<TileViewModel> Projects { get; } = new();
    public ObservableCollection<TileViewModel> Folders { get; } = new();
    public ObservableCollection<TileViewModel> Apps { get; } = new();
    public ObservableCollection<TileGroupViewModel> Groups { get; } = new();
    public ObservableCollection<TileViewModel> Links { get; } = new();
    public bool HasLinks => Links.Count > 0;
    /// <summary>Everything the panel shows, flowing freely: apps first, then folders, projects and links.</summary>
    public ObservableCollection<TileViewModel> PanelTiles { get; } = new();
    public ObservableCollection<TileViewModel> QuickItems { get; } = new();
    public ObservableCollection<TileViewModel> QuickTools { get; } = new();
    /// <summary>Every project and folder, grouped ones included, for the quick bar menu: ungrouped first, then by group.</summary>
    public List<TileViewModel> MenuEntries { get; } = new();
    public ObservableCollection<ClockViewModel> Clocks { get; } = new();

    public ObservableCollection<ClockViewModel> QuickClocks { get; } = new();
    internal static bool IsLocalClock(ClockConfig c) => ClockFormatter.Resolve(c.TimeZoneId).Id == TimeZoneInfo.Local.Id;
    public ClockViewModel? QuickClock { get => _quickClock; private set => Set(ref _quickClock, value); }

    private bool _showQuickMenus = true;

    /// <summary>Projects and Folders menu buttons at the start of the quick bar.</summary>
    public bool ShowQuickMenus { get => _showQuickMenus; private set => Set(ref _showQuickMenus, value); }

    // ---------------------------------------------------------------- pins and positions

    /// <summary>Quick bar pinned: stays on screen and on top, doesn't hide after use, opens at its saved spot.</summary>
    public bool QuickBarPinned
    {
        get => Config.Windows.QuickBarPinned;
        set
        {
            if (Config.Windows.QuickBarPinned == value) return;
            Config.Windows.QuickBarPinned = value;
            if (value && _quick is not null)
            {
                // Remember where it is right now, so it comes back here.
                Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(_quick).Handle, out var r);
                if (_quick.IsVisible) Config.Windows.QuickBarAt = new ScreenPoint(r.Left, r.Top);
            }
            Raise();
            SaveWindowState();
        }
    }

    /// <summary>Panel pinned: stays above other windows instead of dropping back to the desktop.</summary>
    public bool PanelPinned
    {
        get => Config.Windows.PanelPinned;
        set
        {
            if (Config.Windows.PanelPinned == value) return;
            Config.Windows.PanelPinned = value;
            Raise();
            SaveWindowState();
            if (value) _panel?.PinOnTop();
            else if (_panel is { IsActive: false }) _panel.SendToDesktop();
        }
    }

    public void SaveQuickBarPosition(ScreenPoint at)
    {
        Config.Windows.QuickBarAt = at;
        SaveWindowState();
    }

    public void SavePanelPosition(ScreenPoint at)
    {
        Config.Windows.PanelAt = at;
        SaveWindowState();
    }

    private void SaveWindowState()
    {
        try
        {
            ConfigStore.Save(ConfigPath, Config);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    // ---------------------------------------------------------------- lifecycle

    public void Start()
    {
        LoadConfig();
        Theme.Apply(Config.Appearance);
        // Tiles take their glyph colours from the theme: rebuild them when it changes.
        Theme.Changed += BuildTiles;
        _quick = new QuickBarWindow(this);
        _panel = new PanelWindow(this);
        _quick.ApplyAppearance(Config.Appearance);
        _panel.ApplyAppearance(Config.Appearance);
        StartUsageMeters();
        CreateTray();
        RegisterHotkeys();
        WatchConfig();

        _timer.Tick += (_, _) => OnTick();
        _timer.Start();

        _search = new SearchService(System.Windows.Threading.Dispatcher.CurrentDispatcher, () => Config, SavedSearchItems,
            Path.Combine(ConfigStore.DefaultDirectory, "search-history.json"));
        if (PanelPinned) _panel.PinOnTop();
        else if (Config.ShowPanelOnDesktop) _panel.ShowOnDesktop();
        if (QuickBarPinned) _quick.ShowAtCursor(activate: false); // pinned: back at its spot, without taking focus
        // No "WinSpace is running" notification: it starts quietly; the tray icon shows it's there.
    }

    public void Dispose()
    {
        _timer.Stop();
        _hotkeys?.Dispose();
        _doubleTap?.Dispose();
        _hover?.Dispose();
        _badge?.Dispose();
        _spell?.Dispose();
        _watcher?.Dispose();
        _gitWatcher?.Dispose();
        _search?.Dispose();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
    }

    /// <summary>Snapshot mode with made-up settings: nothing from this PC's settings, folders or git repos.</summary>
    private bool _demo;

    private void LoadConfig()
    {
        Config = _demo ? DemoConfig.Create() : ConfigStore.Load(ConfigPath, () => DefaultConfig.Create(FindOwnSolutionFolder()));
        _vsCode = LaunchPlanner.FindVsCode(File.Exists);
        if (_spell is null) _spell = new SpellFixer(() => Config, RememberWord);
        else _spell.Reload();
        _hover ??= new HoverSpellWatcher(() => Config, _spell);
        _hover.Configure(Config.Spelling);
        _badge ??= new FieldBadgeWatcher(() => Config, _spell, SaveBadgeOffset);
        _badge.Configure(Config.Spelling);
        if (!_demo) LocalWriter.Configure(Config.Spelling.ImproveOn, Config.Spelling.ImproveKeepMinutes);
        _search?.Local.RootsMayHaveChanged();
        Raise(nameof(QuickBarPinned));
        Raise(nameof(PanelPinned));
        BuildTiles();
        if (_demo)
        {
            _gitWatcher?.Dispose();
            _gitWatcher = null;
            foreach (var t in Projects) t.Git = DemoConfig.Git(t.Name);
        }
        else
        {
            _gitWatcher ??= new GitWatcher(System.Windows.Threading.Dispatcher.CurrentDispatcher, () => Projects.Concat(Folders).ToList());
            _gitWatcher.ApplyCached();
            _gitWatcher.Refresh();
        }
        BuildClocks();
        if (!_demo) CleanUpMedia();
        RefreshRecent();
        RaiseRecording();
        Raise(nameof(ScreenshotFolderTooltip));
        Raise(nameof(RecordingFolderTooltip));
        OnTick(force: true);
    }

    public void Reload()
    {
        try
        {
            LoadConfig();
            RegisterHotkeys();
            UpdatePanelTexts();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Settings not loaded", ex.Message);
        }
    }

    /// <summary>On first run, offers the folder WinSpace was built from as a project.</summary>
    private static IEnumerable<string> FindOwnSolutionFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (dir.GetFiles("WinSpace.sln*").Length > 0)
            {
                yield return dir.FullName;
                yield break;
            }
            dir = dir.Parent;
        }
    }

    // ---------------------------------------------------------------- tiles

    private void BuildTiles()
    {
        Projects.Clear();
        Folders.Clear();
        Apps.Clear();
        Groups.Clear();
        Links.Clear();
        PanelTiles.Clear();
        QuickItems.Clear();
        QuickTools.Clear();
        MenuEntries.Clear();

        foreach (var saved in Config.Items)
        {
            // A folder that is a git repository (or has its Code switch on) is a code project.
            var kind = WinSpace.Core.Projects.Effective(saved, IsRepoPath);
            var item = kind == saved.Kind ? saved : Clone(saved, kind);
            var tile = CreateTile(item);
            tile.Saved = saved;
            // With the Projects and Folders menus on, those two kinds live in the menus instead of as icons.
            var inMenu = Config.QuickBarMenus && item.Kind is ItemKind.Project or ItemKind.Folder;
            // The panel shows simple rows by type (Apps, Folders, Code projects); groups only order the quick bar menu.
            var list = item.Kind switch
            {
                ItemKind.Project => Projects,
                ItemKind.Folder => Folders,
                ItemKind.App => Apps,
                _ => Links,
            };
            list.Add(tile);
            if (item.Kind is ItemKind.Project or ItemKind.Folder) MenuEntries.Add(tile);
            if (item.OnQuickBar && !inMenu) QuickItems.Add(tile);
        }

        // Keep groups together in the menu: ungrouped first, then each group in the order it first appears.
        var order = MenuEntries.Select(t => t.Group ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var sorted = MenuEntries
            .OrderBy(t => t.Section == "Projects" ? 0 : 1) // projects first, folders after
            .ThenBy(t => t.Group is null ? -1 : order.FindIndex(g => g.Equals(t.Group, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        MenuEntries.Clear();
        MenuEntries.AddRange(sorted);

        foreach (var tile in Apps.Concat(Folders).Concat(Projects).Concat(Links)) PanelTiles.Add(tile);

        var screenshot = new TileViewModel("Screenshot at cursor", Glyphs.Camera, StartCapture) { Detail = Config.Hotkeys.Screenshot };
        var lockPc = new TileViewModel("Lock PC", Glyphs.Lock, LockPc) { Detail = "Win+L" };
        // The panel's tools (reload, screenshot, folder, lock, settings) are buttons in its header.
        Raise(nameof(HasLinks));

        var record = new TileViewModel("Record screen", Glyphs.Video, ToggleRecording) { Detail = $"{Config.Hotkeys.Record} · again to stop" };
        QuickTools.Add(screenshot);
        QuickTools.Add(record);
        QuickTools.Add(lockPc);
        ShowQuickMenus = Config.QuickBarMenus;
    }

    // ---------------------------------------------------------------- right-click on a saved tile

    /// <summary>Takes a saved item out of your list and saves.</summary>
    public void RemoveSaved(TileViewModel tile)
    {
        if (tile.Saved is not { } saved) return;
        Config.Items.Remove(saved);
        SaveAndReload($"removed {saved.Name}");
    }

    /// <summary>Turns a folder's Code switch on or off: open it in VS Code even without a .git.</summary>
    public void SetCode(TileViewModel tile, bool code)
    {
        if (tile.Saved is not { Kind: ItemKind.Folder } saved) return;
        saved.Code = code;
        SaveAndReload($"{saved.Name} opens as {(code ? "code" : "a folder")}");
    }

    private void SaveAndReload(string what)
    {
        try
        {
            ConfigStore.Save(ConfigPath, Config);
            Log.Info("saved list: " + what);
            Reload();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Could not save", ex.Message);
        }
    }

    /// <summary>Whether a saved folder is a git repository (the made-up ones in the pictures count too).</summary>
    private static bool IsRepoPath(string path) => CodeIcon.IsRepo(path);

    private static LaunchItem Clone(LaunchItem item, ItemKind kind) => new()
    {
        Name = item.Name, Kind = kind, Path = item.Path, Arguments = item.Arguments, ProcessName = item.ProcessName,
        StartMinimized = item.StartMinimized, OnQuickBar = item.OnQuickBar, Group = item.Group, NewWindow = item.NewWindow, Code = item.Code,
    };

    private TileViewModel CreateTile(LaunchItem item)
    {
        var path = LaunchPlanner.Expand(item.Path);
        var resolved = item.Kind == ItemKind.App ? LaunchPlanner.ResolveOnPath(path, LaunchPlanner.PathDirectories(), File.Exists) : null;
        var missing = !LaunchPlanner.Exists(item, File.Exists, Directory.Exists) || (item.Kind == ItemKind.App && resolved is null);
        if (_demo && item.Kind is ItemKind.Project or ItemKind.Folder) missing = false; // made-up folders for the docs pictures
        var glyph = item.Kind switch
        {
            ItemKind.Project => Glyphs.Code,
            ItemKind.Folder => Glyphs.Folder,
            ItemKind.App when item.NewWindow => Glyphs.Terminal,
            ItemKind.App => Glyphs.App,
            _ => Glyphs.Link,
        };
        var glyphKey = item.Kind switch
        {
            ItemKind.Project => "ProjectGlyphBrush",
            ItemKind.Folder => "FolderGlyphBrush",
            ItemKind.Url => "LinkGlyphBrush",
            _ => "TextBrush",
        };

        return new TileViewModel(item.Name, glyph, () => Launch(item))
        {
            InvokeInFront = () => Launch(item, inFront: true),
            // Store-app aliases (WindowsApps\wt.exe) have no usable icon; the glyph looks better.
            Icon = item.Kind == ItemKind.Project ? VsCodeIcon
                : resolved is not null && !resolved.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ? IconFor(resolved) : null,
            ProcessName = LaunchPlanner.ProcessNameFor(item),
            Detail = missing ? path + "\nNot found: fix the path in settings" : path,
            Path = path,
            Group = string.IsNullOrWhiteSpace(item.Group) ? null : item.Group.Trim(),
            Section = item.Kind == ItemKind.Project ? "Projects" : item.Kind == ItemKind.Folder ? "Folders" : "",
            IsMissing = missing,
            GlyphKey = glyphKey,
        };
    }

    internal static ImageSource? IconFor(string exePath)
    {
        if (!Path.IsPathRooted(exePath) || !File.Exists(exePath)) return null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
            if (icon is null) return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }

    private void BuildClocks()
    {
        Clocks.Clear();
        foreach (var c in Config.Clocks)
        {
            var label = string.IsNullOrWhiteSpace(c.Label) ? c.TimeZoneId : c.Label;
            Clocks.Add(new ClockViewModel(label, ClockFormatter.Resolve(c.TimeZoneId)));
        }
        // The quick bar shows the clocks switched on for it (by default the first that isn't local time).
        QuickClocks.Clear();
        foreach (var i in QuickBarClocks.Pick(Config.Clocks, IsLocalClock)) QuickClocks.Add(Clocks[i]);
        QuickClock = QuickClocks.FirstOrDefault();
    }

    private void OnTick(bool force = false)
    {
        var now = DateTime.UtcNow;
        foreach (var clock in Clocks)
        {
            var r = ClockFormatter.Read(now, clock.Zone, TimeZoneInfo.Local, Config.Use24HourClock);
            clock.Time = r.Time;
            clock.Day = r.Day;
            clock.Offset = r.Offset;
            clock.ZoneShort = r.Zone;
            clock.ZoneName = r.ZoneName;
        }

        if (force || ++_tick % 2 == 0) RefreshRunning();
        if (_tick % 3600 == 0) CleanUpMedia(); // hourly clean-up while running
        if (_tick % 15 == 0) RefreshRecent(); // hides rows after 15 minutes, retries video pictures
    }

    private bool _scanning;

    /// <summary>Scans running processes in the background, then updates the green dots on the UI thread.</summary>
    private async void RefreshRunning()
    {
        if (_scanning) return;
        _scanning = true;
        try
        {
            var running = await System.Threading.Tasks.Task.Run(() =>
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in Process.GetProcesses())
                {
                    try { names.Add(p.ProcessName); }
                    catch { /* process exited */ }
                    finally { p.Dispose(); }
                }
                return names;
            });
            foreach (var tile in Apps.Concat(Groups.SelectMany(g => g.Tiles)))
                if (tile.ProcessName is not null) tile.IsRunning = running.Contains(tile.ProcessName);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        finally
        {
            _scanning = false;
        }
    }

    // ---------------------------------------------------------------- search

    /// <summary>Snapshot mode: let queued UI work run (late search results, icons) for up to <paramref name="ms"/>.</summary>
    private static void PumpFor(int ms, Func<bool> done)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until && !done())
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(20), DispatcherPriority.Background, (s, _) =>
            {
                ((DispatcherTimer)s!).Stop();
                frame.Continue = false;
            }, Dispatcher.CurrentDispatcher);
            Dispatcher.PushFrame(frame);
        }
    }

    private SearchService? _search;
    private readonly Dictionary<string, TileViewModel> _savedByKey = new();

    internal SearchService? Search => _search;

    /// <summary>Your saved projects, folders and apps, as search items (the instant first stage).</summary>
    private IReadOnlyList<SearchItem> SavedSearchItems()
    {
        var list = new List<SearchItem>();
        _savedByKey.Clear();
        foreach (var tile in Projects.Concat(Folders).Concat(Apps))
        {
            var kind = tile.IsProject ? SearchKind.Project : tile.Section == "Folders" ? SearchKind.Folder : SearchKind.App;
            var item = new SearchItem(kind, tile.Name, tile.Path, SearchSource.Saved);
            _savedByKey[item.Key] = tile;
            list.Add(item);
        }
        return list;
    }

    /// <summary>A menu row for a search result: saved items open as they always do; others by type.</summary>
    public TileViewModel TileForResult(SearchItem item, string section)
    {
        // Folders and projects get a star: not saved → saved folder → code project → not saved.
        // Apps get one too: saved to your apps or not.
        TileViewModel? tile = null;
        var isApp = item.Kind == SearchKind.App;
        var starred = isApp || item.Kind is SearchKind.Folder or SearchKind.Project;
        Action? toggle = starred ? () => ToggleFavorite(item, tile!) : null;
        FavoriteState? state = !starred ? null : isApp ? Favorites.AppStateOf(Config, item.Path) : Favorites.StateOf(Config, item.Path);

        if (item.Source == SearchSource.Saved && _savedByKey.TryGetValue(item.Key, out var saved))
        {
            // From search, an app is wanted now: open it in front, even one the bar starts in the background.
            tile = new TileViewModel(saved.Name, saved.Glyph, saved.InvokeInFront)
            {
                Icon = saved.Icon, Path = saved.Path, Group = saved.Group, Section = section, GlyphKey = saved.GlyphKey,
                Search = item, Git = _gitWatcher?.Cached(saved.Path) ?? saved.Git, ToggleFavorite = toggle, Favorite = state,
                OpenInCode = !saved.IsProject && (saved.Git is not null || IsRepo(item)) ? () => OpenInCode(item.Path) : null,
                CodeIcon = VsCodeIcon,
            };
            return tile;
        }
        var (glyph, brushKey) = item.Kind switch
        {
            SearchKind.App => (Glyphs.App, "AppGlyphBrush"),
            SearchKind.Folder => (Glyphs.Folder, "FolderGlyphBrush"),
            SearchKind.Project => (Glyphs.Code, "ProjectGlyphBrush"),
            _ => (Glyphs.File, "SubtleTextBrush"),
        };
        tile = new TileViewModel(item.Name, glyph, () => OpenSearchResult(item))
        {
            Icon = item.Kind == SearchKind.Project ? VsCodeIcon : null,
            Path = item.Kind == SearchKind.App ? "App" : item.Path,
            Section = section,
            GlyphKey = brushKey,
            Search = item,
            ToggleFavorite = toggle,
            Favorite = state,
            OpenInCode = IsRepo(item) ? () => OpenInCode(item.Path) : null,
            CodeIcon = VsCodeIcon,
        };
        return tile;
    }

    /// <summary>
    /// A folder result that is a git repository. The drive index already knows; a folder from elsewhere
    /// (Windows Search, recent) is checked on disk, local drives only so a slow network share never stalls typing.
    /// </summary>
    private static bool IsRepo(SearchItem item)
    {
        if (item.Kind is not (SearchKind.Folder or SearchKind.Project)) return false;
        if (item.IsRepo) return true;
        if (item.Source == SearchSource.Local || item.Path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try
        {
            var git = Path.Combine(item.Path, ".git");
            return Directory.Exists(git) || File.Exists(git);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>VS Code's icon, for the Projects button on the quick bar (null: the built-in badge shows).</summary>
    public ImageSource? VsCodeIcon => _vsCode is null ? null : CodeIcon.Get();

    public bool HasVsCodeIcon => VsCodeIcon is not null;

    public bool ShowCodeBadge => VsCodeIcon is null;

    /// <summary>The code button on a search row: open the repository in VS Code.</summary>
    public void OpenInCodeFromMenu(TileViewModel tile, string query)
    {
        if (tile.Search is { } item) _search?.RecordPick(item, query);
        _quick?.Dismiss();
        try
        {
            tile.OpenInCode?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify($"Could not open {tile.Name} in VS Code", ex.Message);
        }
    }

    private void OpenInCode(string folder) =>
        Launch(new LaunchItem { Kind = ItemKind.Project, Name = Path.GetFileName(folder.TrimEnd('\\')), Path = folder }, inFront: true);

    /// <summary>The star: moves the folder one step and saves; the panel and menus pick it up on reload.</summary>
    private void ToggleFavorite(SearchItem item, TileViewModel tile)
    {
        try
        {
            var next = item.Kind == SearchKind.App
                ? Favorites.ToggleApp(Config, item.Path, item.Name)
                : Favorites.Cycle(Config, item.Path, item.Name);
            tile.Favorite = next;
            ConfigStore.Save(ConfigPath, Config);
            Log.Info($"favourite: {item.Path} is now {next}");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Could not save", ex.Message);
        }
    }

    /// <summary>Fills in real icons for result rows after they're on screen, so typing never waits on icons.</summary>
    public void LoadIconsLater(IEnumerable<TileViewModel> tiles)
    {
        var pending = tiles.Where(t => t.Icon is null && t.Search is { Source: not SearchSource.Saved }).ToList();
        var batch = IconLoader.NewBatch();
        foreach (var t in pending)
        {
            var s = t.Search!;
            var (name, isFile) = s.Kind == SearchKind.App ? (s.Target ?? s.Path, false) : (s.Path, s.Kind == SearchKind.File);
            if (ShellIcon.TryCached(name, isFile, out var cached))
            {
                t.Icon = cached; // seen before: no wait at all
                continue;
            }
            var tile = t;
            IconLoader.Add(batch, () => ShellIcon.For(name, isFile), icon => tile.Icon = icon);
        }
    }

    private void OpenSearchResult(SearchItem item)
    {
        switch (item.Kind)
        {
            case SearchKind.App:
            {
                // Desktop apps' ids end in their exe: if it's running, bring its window up instead of starting another.
                var exe = item.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(item.Path) : null;
                if (exe is not null && FocusRunning(exe)) return;
                Native.AllowSetForegroundWindow(Native.ASFW_ANY);
                Process.Start(new ProcessStartInfo("explorer.exe", LaunchPlanner.Quote(item.Target ?? item.Path)))?.Dispose();
                if (exe is not null) BringUpWhenReady(exe);
                break;
            }
            case SearchKind.Folder:
            case SearchKind.Project:
                OpenInExplorer(item.Path);
                break;
            default:
                if (!File.Exists(item.Path))
                {
                    Notify("File not found", item.Path);
                    return;
                }
                Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true })?.Dispose();
                break;
        }
    }

    /// <summary>Runs a menu row and remembers the pick (with what you typed) for next time.</summary>
    public void RunFromMenu(TileViewModel tile, string query)
    {
        if (tile.Search is { } item) _search?.RecordPick(item, query);
        else if (tile.Path.Length > 0)
            _search?.RecordPick(new SearchItem(tile.IsProject ? SearchKind.Project : SearchKind.Folder, tile.Name, tile.Path, SearchSource.Saved), query);
        Run(tile);
    }

    // ---------------------------------------------------------------- actions

    public void Run(TileViewModel tile)
    {
        _quick?.Dismiss();
        try
        {
            tile.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify($"Could not open {tile.Name}", ex.Message);
        }
    }

    /// <param name="inFront">From search: start it in a normal window and bring it to the front (never in the background).</param>
    private void Launch(LaunchItem item, bool inFront = false)
    {
        var processName = LaunchPlanner.ProcessNameFor(item);
        if (!item.NewWindow && processName is not null && FocusRunning(processName)) return;

        var plan = LaunchPlanner.Plan(item, _vsCode);
        if (inFront && item.Kind == ItemKind.App) plan = plan with { Minimized = false, NoWindow = false };
        if (inFront) Native.AllowSetForegroundWindow(Native.ASFW_ANY);
        var psi = new ProcessStartInfo(plan.FileName, plan.Arguments)
        {
            UseShellExecute = plan.UseShellExecute,
            CreateNoWindow = plan.NoWindow,
            WindowStyle = plan.Minimized ? ProcessWindowStyle.Minimized : plan.NoWindow ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
        };
        if (item.NewWindow)
            psi.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); // terminals start at home
        else if (item.Kind == ItemKind.App && Path.IsPathRooted(plan.FileName))
            psi.WorkingDirectory = Path.GetDirectoryName(plan.FileName);
        Process.Start(psi)?.Dispose();

        if (item.Kind == ItemKind.App && !item.NewWindow)
        {
            Notify(item.Name, plan.Minimized ? "Starting in the background" : "Starting");
            RefreshSoon();
            if (inFront && processName is not null) BringUpWhenReady(processName);
        }
    }

    /// <summary>
    /// After starting an app, watch for its window (up to 15 s) and bring it to the front. Also covers apps
    /// already running in the tray, which show their window when started again.
    /// </summary>
    private static void BringUpWhenReady(string processName)
    {
        var started = DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            var hwnd = MainWindowOf(processName);
            if (hwnd != IntPtr.Zero)
            {
                timer.Stop();
                if (Native.GetForegroundWindow() != hwnd)
                {
                    Native.ShowWindow(hwnd, Native.IsIconic(hwnd) ? Native.SW_RESTORE : Native.SW_SHOW);
                    Native.ForceForeground(hwnd);
                }
            }
            else if (DateTime.UtcNow - started > TimeSpan.FromSeconds(15))
            {
                timer.Stop();
            }
        };
        timer.Start();
    }

    private static IntPtr MainWindowOf(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            return processes.Select(p => p.MainWindowHandle).FirstOrDefault(h => h != IntPtr.Zero);
        }
        finally
        {
            foreach (var p in processes) p.Dispose();
        }
    }

    /// <summary>Brings an already running app's window to the front. False when it has no window (tray only).</summary>
    private static bool FocusRunning(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            if (processes.Length == 0) return false;
            var withWindow = processes.FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
            if (withWindow is null) return false;
            var hwnd = withWindow.MainWindowHandle;
            Native.ShowWindow(hwnd, Native.IsIconic(hwnd) ? Native.SW_RESTORE : Native.SW_SHOW);
            Native.ForceForeground(hwnd);
            return true;
        }
        finally
        {
            foreach (var p in processes) p.Dispose();
        }
    }

    private void RefreshSoon()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        t.Tick += (_, _) => { t.Stop(); RefreshRunning(); };
        t.Start();
    }

    public void ToggleFromHotkey()
    {
        if (_quick is null || _panel is null) return;
        Log.Info($"quick bar key: bar visible={_quick.IsVisible}, panel in front={_panel.IsInFront}");
        RememberCurrentApp();
        _gitWatcher?.Refresh(); // fresh git marks for the panel and menu (skipped if checked moments ago)
        switch (HotkeyCycle.Next(_quick.IsVisible, QuickBarPinned, _quick.IsActive, _panel.IsInFront))
        {
            case HotkeyStep.ShowPanel:
                _quick.Dismiss(); // a pinned bar stays put
                _panel.BringToFront();
                break;
            case HotkeyStep.PanelBack:
                _panel.SendToDesktop();
                break;
            default:
                _quick.ShowAtCursor();
                break;
        }
    }

    /// <summary>Notes the app you are in, so closing WinSpace's windows can hand focus back to it.</summary>
    private void RememberCurrentApp()
    {
        var other = Native.ForegroundOfOtherApp();
        if (other == IntPtr.Zero) return;
        if (_quick is not null) _quick.ReturnFocusTo = other;
        if (_panel is not null) _panel.ReturnFocusTo = other;
    }

    public void ShowPanelInFront()
    {
        RememberCurrentApp();
        _gitWatcher?.Refresh();
        _quick?.Dismiss();
        _panel?.BringToFront();
    }

    public void FixSpelling()
    {
        if (!Config.Spelling.Enabled) return; // turned off in Settings
        if (_spell is not null) _ = _spell.FixAsync();
    }

    private bool _smartKeyBusy;

    /// <summary>The fix-spelling key: fixes text when you are in a text field, otherwise takes a screenshot.</summary>
    private async void FixSpellingOrScreenshot()
    {
        if (_smartKeyBusy) return;
        _smartKeyBusy = true;
        try
        {
            var spelling = Config.Spelling;
            var window = Native.GetForegroundWindow();
            var app = KeySender.ForegroundProcessName() ?? "";
            bool Listed(List<string> names) => names.Exists(n => string.Equals(n, app, StringComparison.OrdinalIgnoreCase));

            bool? editable = null;
            var hasCaret = false;
            if (spelling.ScreenshotWhenNoText && !Listed(spelling.ExcludedApps))
            {
                hasCaret = Native.HasCaret(window);
                if (!hasCaret && !Listed(spelling.TextApps)) editable = await TextFocusProbe.IsEditableFocusAsync();
            }

            var action = SmartKey.Decide(spelling.ScreenshotWhenNoText, Listed(spelling.ExcludedApps), editable, hasCaret, Listed(spelling.TextApps));
            if (action == SmartKeyAction.Screenshot) StartCapture();
            else FixSpelling();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        finally
        {
            _smartKeyBusy = false;
        }
    }

    /// <summary>From a tile: get out of the way so the previous app has focus again, then fix.</summary>
    private void FixSpellingFromTile()
    {
        _quick?.Dismiss();
        _panel?.SendToDesktop();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            FixSpelling();
        };
        t.Start();
    }

    /// <summary>Self-check used by "WinSpace.exe --fix-text": corrects text without touching any app.</summary>
    public string CorrectForTest(string text)
    {
        Config = ConfigStore.Load(ConfigPath, () => DefaultConfig.Create(FindOwnSolutionFolder()));
        _spell = new SpellFixer(() => Config, _ => { });
        return _spell.Describe(text);
    }

    /// <summary>Where the badge was dragged to in this app: saved in settings so it lasts.</summary>
    private void SaveBadgeOffset(string app, BadgeOffset offset)
    {
        Config.Spelling.BadgeOffsets[app] = offset;
        try
        {
            ConfigStore.Save(ConfigPath, Config);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>"Add to my dictionary": saved in settings so it lasts.</summary>
    private void RememberWord(string word)
    {
        if (Config.Spelling.NeverChange.Contains(word, StringComparer.OrdinalIgnoreCase)) return;
        Config.Spelling.NeverChange.Add(word);
        try
        {
            ConfigStore.Save(ConfigPath, Config);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    public void LockPc()
    {
        _quick?.Dismiss();
        Native.LockWorkStation();
    }

    public void StartCapture()
    {
        CaptureChipWindow.Dismiss(); // the last card stays out of the new shot
        _quick?.Hide(); // even when pinned: keep it out of the shot, it comes back after
        _panel?.SendToDesktop();
        // Let the quick bar fade out before freezing the screen.
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            try
            {
                var overlay = new CaptureOverlay(this);
                overlay.Closed += (_, _) =>
                {
                    if (QuickBarPinned) _quick?.ShowAtCursor(activate: false);
                };
                overlay.Show();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Notify("Screenshot failed", ex.Message);
            }
        };
        t.Start();
    }

    public string ScreenshotFolder => LaunchPlanner.Expand(Config.Screenshot.SaveFolder);

    public string ScreenshotFolderTooltip =>
        Config.Screenshot.KeepDays > 0 ? $"{ScreenshotFolder}\nShots older than {Config.Screenshot.KeepDays} days are deleted" : ScreenshotFolder;

    // ---------------------------------------------------------------- recent screenshots and recordings (panel)

    /// <summary>Your newest screenshots and recordings, newest first, each shown for 15 minutes.</summary>
    public ObservableCollection<MediaViewModel> Recent { get; } = new();
    public bool HasRecent => Recent.Count > 0;

    private readonly HashSet<string> _closedMedia = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TimeSpan> _recordingLengths = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="area">Where the screenshot was on screen, in pixels: the card's picture flies in from there.</param>
    public void OnCaptured(string file, PixelRect? area = null)
    {
        RefreshRecent();
        var copied = Config.Screenshot.CopyToClipboard;
        if (!Config.Screenshot.ShowChip)
        {
            Notify("Screenshot saved", (copied ? "Copied. " : "") + "Edit it from the panel.");
            return;
        }
        try
        {
            var (width, height) = ImageFiles.Size(file);
            var picture = ImageFiles.Load(file, decodeWidth: width > 1600 ? 1600 : 0);
            var media = MakeMediaRow(new MediaFile(file, DateTime.UtcNow, false), File.GetLastWriteTimeUtc(file));
            CaptureChipWindow.Show(picture, video: false, $"{width}×{height}" + (copied ? " · copied" : ""), area,
                () => OpenMedia(media), () => ShowMediaInFolder(media));
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Screenshot saved", (copied ? "Copied. " : "") + "Edit it from the panel.");
        }
    }

    /// <summary>The card after a recording: its last frame (taken from the screen) flies in from where it was recorded.</summary>
    private void ShowRecordingChip(string path, TimeSpan elapsed, bool copied, PixelRect? area, ImageSource? lastFrame)
    {
        var detail = $"{RecordingMath.Elapsed(elapsed)} · {RecordingMath.Size(new FileInfo(path).Length)}" + (copied ? " · copied" : "");
        try
        {
            var picture = lastFrame ?? ShellIcon.Thumbnail(path, 320);
            if (!Config.Recording.ShowChip || picture is null)
            {
                Notify("Recording saved", detail + (copied ? ", paste it anywhere" : ""));
                return;
            }
            var media = MakeMediaRow(new MediaFile(path, DateTime.UtcNow, true), File.GetLastWriteTimeUtc(path));
            CaptureChipWindow.Show(picture, video: true, detail, area,
                () => OpenMedia(media), () => ShowMediaInFolder(media));
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Recording saved", detail);
        }
    }

    /// <summary>A picture of part of the screen (pixels), at most 1280 wide: the recording's last frame for the card.</summary>
    private static ImageSource? GrabScreen(PixelRect? area)
    {
        if (area is not { Width: > 0, Height: > 0 } r) return null;
        try
        {
            using var shot = new System.Drawing.Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(shot))
                g.CopyFromScreen(r.X, r.Y, 0, 0, new System.Drawing.Size(r.Width, r.Height), System.Drawing.CopyPixelOperation.SourceCopy);
            var scale = Math.Min(1.0, 1280.0 / r.Width);
            using var small = scale < 1 ? new System.Drawing.Bitmap(shot, Math.Max(1, (int)(r.Width * scale)), Math.Max(1, (int)(r.Height * scale))) : (System.Drawing.Bitmap)shot.Clone();
            var hBitmap = small.GetHbitmap();
            try
            {
                var source = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                Native.DeleteObject(hBitmap);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return null;
        }
    }

    /// <summary>Kept for the editor: a saved edit refreshes the list (and its picture).</summary>
    public void RefreshLastShot() => RefreshRecent();

    /// <summary>Deletes files past their keep-days.</summary>
    private void CleanUpMedia()
    {
        try
        {
            ScreenshotStore.DeleteOlderThan(ScreenshotFolder, Config.Screenshot.KeepDays, DateTime.UtcNow);
            ScreenshotStore.DeleteOlderThan(RecordingFolder, Config.Recording.KeepDays, DateTime.UtcNow, "*.mp4");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>Rebuilds the panel's recent list from both folders.</summary>
    public void RefreshRecent()
    {
        try
        {
            var files = new List<MediaFile>();
            void Add(string folder, string pattern, bool video)
            {
                if (!Directory.Exists(folder)) return;
                foreach (var f in new DirectoryInfo(folder).EnumerateFiles(pattern))
                    files.Add(new MediaFile(f.FullName, f.CreationTimeUtc, video));
            }
            Add(ScreenshotFolder, "*.png", false);
            Add(RecordingFolder, "*.mp4", true);
            ShowRecent(RecentMedia.Visible(files, DateTime.UtcNow, _closedMedia));
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private void ShowRecent(IReadOnlyList<MediaFile> visible)
    {
        // Keep rows (and their pictures) that are still there; refresh a picture if the file changed (an edit).
        var old = Recent.ToDictionary(m => m.Path, StringComparer.OrdinalIgnoreCase);
        var rows = new List<MediaViewModel>();
        foreach (var file in visible)
        {
            var stamp = File.GetLastWriteTimeUtc(file.Path);
            if (old.TryGetValue(file.Path, out var row) && row.Stamp == stamp && row.Thumbnail is not null) rows.Add(row);
            else rows.Add(MakeMediaRow(file, stamp));
        }
        if (rows.SequenceEqual(Recent)) return;
        Recent.Clear();
        foreach (var r in rows) Recent.Add(r);
        Raise(nameof(HasRecent));
    }

    private MediaViewModel MakeMediaRow(MediaFile file, DateTime stamp)
    {
        var when = RecentMedia.When(file.CreatedUtc.ToLocalTime(), DateTime.Today);
        if (file.IsVideo)
        {
            var size = RecordingMath.Size(new FileInfo(file.Path).Length);
            var length = _recordingLengths.TryGetValue(file.Path, out var t) ? RecordingMath.Elapsed(t) + " · " : "";
            return new MediaViewModel(file.Path, true, ShellIcon.Thumbnail(file.Path, 160), "Recording", $"{when} · {length}{size}", stamp);
        }
        var (width, height) = ImageFiles.Size(file.Path);
        return new MediaViewModel(file.Path, false, ImageFiles.Load(file.Path, decodeWidth: width > 180 ? 180 : 0), "Screenshot",
            $"{when} · {width}×{height}", stamp);
    }

    /// <summary>× on a row: hides only that one.</summary>
    public void CloseMedia(MediaViewModel media)
    {
        _closedMedia.Add(media.Path);
        RefreshRecent();
    }

    /// <summary>The main action: edit a screenshot, play a recording.</summary>
    public void OpenMedia(MediaViewModel media)
    {
        if (!File.Exists(media.Path))
        {
            RefreshRecent();
            return;
        }
        _panel?.SendToDesktop();
        if (media.IsVideo)
        {
            Process.Start(new ProcessStartInfo(media.Path) { UseShellExecute = true })?.Dispose();
            return;
        }
        var editor = new ScreenshotEditor(this, media.Path);
        editor.Show();
        editor.Activate();
    }

    public void CopyMedia(MediaViewModel media)
    {
        if (!File.Exists(media.Path)) return;
        if (media.IsVideo)
        {
            Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { media.Path });
            Notify("Recording copied", "Paste it into a chat or a folder.");
        }
        else
        {
            Clipboard.SetImage(ImageFiles.Load(media.Path));
            Notify("Screenshot copied", Path.GetFileName(media.Path));
        }
    }

    public void ShowMediaInFolder(MediaViewModel media)
    {
        if (File.Exists(media.Path))
            Process.Start(new ProcessStartInfo("explorer.exe", "/select," + LaunchPlanner.Quote(media.Path)))?.Dispose();
        else OpenInExplorer(Path.GetDirectoryName(media.Path) ?? ScreenshotFolder);
    }

    public void OpenScreenshotFolder()
    {
        Directory.CreateDirectory(ScreenshotFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", LaunchPlanner.Quote(ScreenshotFolder)))?.Dispose();
    }

    // ---------------------------------------------------------------- screen recording

    private ScreenRecorder? _recorder;
    private RecordingHud? _recordHud;
    private RecordingFrame? _recordFrame;
    private bool _pickingRecording;
    private IntPtr _recordingWindow; // the window being recorded, if it's a window: where the card's picture flies from

    public bool IsRecording => _recorder is not null;
    public string RecordingFolder => LaunchPlanner.Expand(Config.Recording.SaveFolder);
    public string RecordingFolderTooltip =>
        Config.Recording.KeepDays > 0 ? $"Recordings: {RecordingFolder}\nOlder than {Config.Recording.KeepDays} days are deleted" : $"Recordings: {RecordingFolder}";

    public void OpenRecordingFolder()
    {
        Directory.CreateDirectory(RecordingFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", LaunchPlanner.Quote(RecordingFolder)))?.Dispose();
    }

    public string RecordTooltip =>
        IsRecording ? $"Stop recording ({Config.Hotkeys.Record})"
        : _ready is not null ? $"Start recording ({Config.Hotkeys.Record})"
        : $"Record screen ({Config.Hotkeys.Record})";

    /// <summary>What was picked to record, shown and waiting for Start.</summary>
    private sealed record RecordTarget(
        RecordMode Mode,
        PixelRect Absolute,  // what's recorded, in screen coordinates (for a window: where it is now)
        PixelRect HudArea,   // what the controls sit next to
        PixelRect Screen,    // where the controls may go
        string Label,        // what the controls say is being recorded
        AppWindow? Window = null);

    private RecordTarget? _ready;

    /// <summary>
    /// The record key, header button, quick bar and tray: the record menu (area, last area, window, a display,
    /// all displays), then Ready, then Start, then Stop.
    /// </summary>
    public void ToggleRecording()
    {
        if (_recorder is not null)
        {
            StopRecording(discard: false);
            return;
        }
        if (_ready is not null)
        {
            StartReadyRecording();
            return;
        }
        if (_pickingRecording) return;
        _pickingRecording = true;
        _quick?.Hide();
        _panel?.SendToDesktop();
        try
        {
            var menu = new RecordModeMenu(RecordChoices());
            menu.Closed += (_, _) => _pickingRecording = false;
            menu.Show();
        }
        catch (Exception ex)
        {
            _pickingRecording = false;
            Log.Error(ex);
            Notify("Recording failed", ex.Message);
        }
    }

    /// <summary>The displays, with their handles and Windows' names, in physical pixels.</summary>
    private static List<(IntPtr Monitor, PixelRect Bounds, string Name)> Displays() =>
        Forms.Screen.AllScreens.Select(s =>
        {
            var b = s.Bounds;
            var center = new Native.POINT { X = b.X + b.Width / 2, Y = b.Y + b.Height / 2 };
            return (Native.MonitorFromPoint(center, Native.MONITOR_DEFAULTTONEAREST), new PixelRect(b.X, b.Y, b.Width, b.Height),
                RecordingMath.DisplayName(s.DeviceName) + (s.Primary ? " (main)" : ""));
        }).ToList();

    private List<RecordChoice> RecordChoices()
    {
        var displays = Displays();
        var bounds = displays.Select(d => d.Bounds).ToList();
        var choices = new List<RecordChoice>
        {
            new("\uE7A8", "Area", displays.Count > 1 ? "Drag a box, even across displays" : "Drag a box to record", System.Windows.Input.Key.A,
                () => Pick(new RecordPicker(PrepareArea))),
        };
        if (Config.Recording.LastArea?.Resolve(bounds) is { } last)
        {
            var absolute = new PixelRect(last.Display.X + last.Area.X, last.Display.Y + last.Area.Y, last.Area.Width, last.Area.Height);
            choices.Add(new("\uE81C", "Last area", $"{last.Area.Width} × {last.Area.Height} · {AreaPlace(absolute)}", System.Windows.Input.Key.L,
                () => PrepareArea(absolute, false)));
        }
        choices.Add(new("\uE737", "Window", "Click an app window to record it", System.Windows.Input.Key.W, () => Pick(new WindowPicker(PrepareWindow))));
        choices.Add(new("\uE7F4", "Full screen", displays.Count > 1 ? "Click the display to record" : "The whole display",
            System.Windows.Input.Key.F, () =>
            {
                if (displays.Count == 1) PrepareArea(displays[0].Bounds with { Width = displays[0].Bounds.Width & ~1, Height = displays[0].Bounds.Height & ~1 }, true);
                else Pick(new RecordPicker(PrepareArea, displayOnly: true));
            }));
        if (displays.Count > 1)
            choices.Add(new("\uEBC6", "All screens", $"All {displays.Count} displays in one video", System.Windows.Input.Key.S, PrepareAllScreens));
        return choices;
    }

    /// <summary>Opens a picker; the record button stays busy until it closes.</summary>
    private void Pick(Window picker)
    {
        _pickingRecording = true;
        picker.Closed += (_, _) => _pickingRecording = false;
        picker.Show();
    }

    /// <summary>"Display 1", or "across 2 displays".</summary>
    private static string AreaPlace(PixelRect absolute)
    {
        var displays = Displays();
        var i = RecordingMath.DisplayHolding(absolute, displays.Select(d => d.Bounds).ToList());
        if (i >= 0) return displays[i].Name;
        var touched = RecordingMath.SplitArea(absolute, displays.Select(d => d.Bounds).ToList()).Count;
        return $"across {touched} displays";
    }

    /// <summary>An area (or a whole display), in screen coordinates.</summary>
    private void PrepareArea(PixelRect absolute, bool wholeDisplay)
    {
        var displays = Displays();
        var bounds = displays.Select(d => d.Bounds).ToList();
        var i = RecordingMath.DisplayHolding(absolute, bounds);
        var screen = i >= 0 ? bounds[i] : RecordingMath.Union(bounds);
        if (wholeDisplay && i >= 0)
        {
            Prepare(new RecordTarget(RecordMode.Screen, absolute, absolute, screen, displays[i].Name));
            return;
        }
        Prepare(new RecordTarget(RecordMode.Area, absolute, absolute, screen, $"Area · {AreaPlace(absolute)}"));
    }

    /// <summary>The outline was dragged: the recording (or what will be recorded) and the controls follow.</summary>
    private void MoveRecordingArea(PixelRect area)
    {
        var bounds = Displays().Select(d => d.Bounds).ToList();
        var i = RecordingMath.DisplayHolding(area, bounds);
        var screen = i >= 0 ? bounds[i] : RecordingMath.Union(bounds);
        var label = $"Area · {AreaPlace(area)}";
        _recorder?.MoveTo(area);
        if (_ready is not null) _ready = _ready with { Absolute = area, HudArea = area, Screen = screen, Label = label };
        _recordHud?.MoveArea(area, screen, label);
    }

    private void PrepareWindow(AppWindow window)
    {
        var b = window.Bounds;
        var screen = Forms.Screen.FromPoint(new System.Drawing.Point(b.X + b.Width / 2, b.Y + b.Height / 2)).Bounds;
        Prepare(new RecordTarget(RecordMode.Window, b, b, new PixelRect(screen.X, screen.Y, screen.Width, screen.Height),
            AppNameOf(window), window));
    }

    /// <summary>An app's own name ("Google Chrome"), else its window title.</summary>
    private static string AppNameOf(AppWindow window)
    {
        try
        {
            Native.GetWindowProcessId(window.Handle, out var pid);
            using var process = Process.GetProcessById((int)pid);
            var description = process.MainModule?.FileVersionInfo.FileDescription;
            if (!string.IsNullOrWhiteSpace(description)) return description.Trim();
            if (!string.IsNullOrWhiteSpace(process.ProcessName)) return process.ProcessName;
        }
        catch (Exception)
        {
            // Another user's or an elevated app: fall back to its title.
        }
        return window.Title;
    }

    private void PrepareAllScreens()
    {
        var displays = Displays();
        var bounds = displays.Select(d => d.Bounds).ToList();
        Native.GetCursorPos(out var p);
        var i = RecordingMath.WindowAt(bounds, p.X, p.Y);
        var screen = bounds[Math.Max(0, i)];
        Prepare(new RecordTarget(RecordMode.AllScreens, RecordingMath.Union(bounds), screen, screen, $"All screens ({displays.Count} displays)"));
    }

    /// <summary>After picking: show the outline (for an area) and the controls with a Start button. Nothing is recorded yet.</summary>
    private async void Prepare(RecordTarget target)
    {
        CaptureChipWindow.Dismiss(); // keep the last card out of the recording
        await System.Threading.Tasks.Task.Delay(150); // let the picker fade away first
        try
        {
            if (target.Mode == RecordMode.Area)
            {
                var all = RecordingMath.Union(Displays().Select(d => d.Bounds));
                _recordFrame = new RecordingFrame(target.Absolute, all);
                _recordFrame.Moving += MoveRecordingArea;
                _recordFrame.Moved += area => RememberArea(Displays().Select(d => d.Bounds).ToList(), area);
                _recordFrame.Show();
                RememberArea(Displays().Select(d => d.Bounds).ToList(), target.Absolute); // "Last area" right away, Start or not
            }
            _ready = target;
            _recordHud = new RecordingHud(StartReadyRecording, () => StopRecording(false), CancelOrDiscardRecording, Notify, () => Config.Recording.ConfirmSound,
                target.HudArea, target.Screen, followMouse: target.Mode == RecordMode.Area,
                Config.Recording.Microphone, Config.Recording.SystemSound, Config.Hotkeys.Record, target.Label);
            _recordHud.Show();
            RaiseRecording();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Recording failed", ex.Message);
            CancelReadyRecording();
        }
        finally
        {
            if (QuickBarPinned) _quick?.ShowAtCursor(activate: false);
        }
    }

    /// <summary>Start (button or record key) while Ready.</summary>
    private void StartReadyRecording()
    {
        if (_ready is not { } ready || _recorder is not null) return;
        try
        {
            Directory.CreateDirectory(RecordingFolder);
            HideQuickBarFromCapture(true);
            var path = Path.Combine(RecordingFolder, RecordingMath.FileName(DateTime.Now));
            var (fps, cursor) = (Config.Recording.Fps, Config.Recording.ShowCursor);
            var displays = Displays().Select(d => (d.Monitor, d.Bounds)).ToList();
            var recorder = ready.Mode == RecordMode.Window
                ? ScreenRecorder.StartWindow(ready.Window!.Handle, fps, cursor, path)
                : ScreenRecorder.StartRegion(displays, ready.Absolute, fps, cursor, path); // an area, a display or all of them
            recorder.Failed += ex => Application.Current.Dispatcher.BeginInvoke(() =>
            {
                if (_recorder != recorder) return;
                Notify("Recording stopped", ex.Message);
                StopRecording(discard: false);
            });
            _recorder = recorder;
            _recordingWindow = ready.Mode == RecordMode.Window ? ready.Window!.Handle : IntPtr.Zero;
            _ready = null;
            _recordHud?.Attach(recorder);
            RaiseRecording();
            if (ready.Mode == RecordMode.Area) RememberArea(displays.Select(d => d.Bounds).ToList(), ready.Absolute);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Recording failed", ex.Message);
            if (_recorder is not null) StopRecording(discard: true); // never leave a recording running with no controls
            else CancelReadyRecording();
        }
    }

    /// <summary>For "Last area" in the record menu: saved in settings so it lasts.</summary>
    private void RememberArea(IReadOnlyList<PixelRect> displays, PixelRect absolute)
    {
        // Saved against its display, or against all displays together when it crosses them.
        var i = RecordingMath.DisplayHolding(absolute, displays);
        var screen = i >= 0 ? displays[i] : RecordingMath.Union(displays);
        var saved = RecordArea.From(screen, new PixelRect(absolute.X - screen.X, absolute.Y - screen.Y, absolute.Width, absolute.Height));
        var old = Config.Recording.LastArea;
        if (old is not null && System.Text.Json.JsonSerializer.Serialize(old) == System.Text.Json.JsonSerializer.Serialize(saved)) return;
        Config.Recording.LastArea = saved;
        try
        {
            ConfigStore.Save(ConfigPath, Config);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>× on the controls: cancels while Ready, discards while recording.</summary>
    private void CancelOrDiscardRecording()
    {
        if (_recorder is not null) StopRecording(discard: true);
        else CancelReadyRecording();
    }

    private void CancelReadyRecording()
    {
        _ready = null;
        _recordHud?.Close();
        _recordFrame?.Close();
        _recordHud = null;
        _recordFrame = null;
        HideQuickBarFromCapture(false);
        RaiseRecording();
    }

    /// <summary>
    /// While recording, the quick bar (and its menus, which live in the same window) stays visible to you but is
    /// left out of the video. Only while recording, so screen sharing still shows it otherwise.
    /// </summary>
    private void HideQuickBarFromCapture(bool hide)
    {
        if (_quick is not null) _quick.KeepOutOfCaptures = hide;
    }

    public async void StopRecording(bool discard)
    {
        var recorder = _recorder;
        if (recorder is null) return;
        _recorder = null;
        _recordHud?.Close();
        _recordFrame?.Close();
        _recordHud = null;
        _recordFrame = null;
        HideQuickBarFromCapture(false);
        RaiseRecording();
        var elapsed = recorder.Elapsed;
        // Where it was recorded, for the card's fly-in: the window's place, or the area or display.
        PixelRect? area = _recordingWindow != IntPtr.Zero && Native.GetWindowRect(_recordingWindow, out var wr)
            ? new PixelRect(wr.Left, wr.Top, wr.Right - wr.Left, wr.Bottom - wr.Top)
            : recorder.Region is { Width: > 0 } region ? region : null;
        _recordingWindow = IntPtr.Zero;
        try
        {
            var path = await recorder.StopAsync();
            if (discard)
            {
                TryDelete(path);
                Notify("Recording discarded", "");
                return;
            }
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
            {
                TryDelete(path);
                Notify("Recording failed", "Nothing was recorded.");
                return;
            }
            var copied = false;
            if (Config.Recording.CopyToClipboard)
            {
                try
                {
                    Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
                    copied = true;
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
            }
            _recordingLengths[path] = elapsed;
            RefreshRecent();
            ShowRecordingChip(path, elapsed, copied, area, Config.Recording.ShowChip ? GrabScreen(area) : null);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Recording failed", ex.Message);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { Log.Error(ex); }
    }

    private void RaiseRecording()
    {
        Raise(nameof(IsRecording));
        Raise(nameof(RecordTooltip));
    }

    public void OpenInExplorer(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                Notify("Folder not found", folder);
                return;
            }
            _quick?.Dismiss();
            Process.Start(new ProcessStartInfo("explorer.exe", LaunchPlanner.Quote(folder)))?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private SettingsWindow? _settings;

    /// <summary>Opens the settings window (or brings it forward if it is already open).</summary>
    public void OpenSettings()
    {
        _quick?.Dismiss();
        _panel?.SendToDesktop();
        if (_settings is not null)
        {
            _settings.Activate();
            return;
        }
        _settings = new SettingsWindow(new SettingsHost(
            Current: () => Config,
            Save: config =>
            {
                ConfigStore.Save(ConfigPath, config);
                Reload();
            },
            IsAutostartOn: IsAutostartOn,
            SetAutostart: SetAutostart,
            PauseHotkeys: PauseHotkeys,
            OpenFile: OpenSettingsFile,
            ClearSearchHistory: () => _search?.ClearHistory(),
            IndexStatus: () => _search?.Local.Current is { Count: > 0 } i
                ? $"Now: {i.Folders:N0} folders and {i.Files:N0} files in {string.Join(", ", i.Roots)}, updated {i.BuiltUtc.ToLocalTime():g}."
                : "Not built yet.",
            RebuildIndex: () => _search?.Local.RebuildSoon()));
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
        Native.ForceForeground(new System.Windows.Interop.WindowInteropHelper(_settings).Handle);
        _settings.Activate();
    }

    /// <summary>The raw settings file, for advanced edits.</summary>
    public void OpenSettingsFile()
    {
        var editor = _vsCode ?? "notepad.exe";
        Process.Start(new ProcessStartInfo(editor, LaunchPlanner.Quote(ConfigPath)))?.Dispose();
    }

    private bool _hotkeysPaused;

    /// <summary>While the settings window is in front, its shortcut boxes need the keys WinSpace normally grabs.</summary>
    private void PauseHotkeys(bool pause)
    {
        if (pause == _hotkeysPaused) return;
        _hotkeysPaused = pause;
        if (pause) _hotkeys?.UnregisterAll();
        else RegisterHotkeys();
    }

    // ---------------------------------------------------------------- hotkeys, tray, config watch

    private void RegisterHotkeys()
    {
        _hotkeys ??= new HotkeyManager();
        _hotkeys.UnregisterAll();
        if (_hotkeysPaused) return; // the settings window is recording a shortcut
        var failed = new List<string>();
        if (!_hotkeys.Register(Config.Hotkeys.QuickBar, ToggleFromHotkey)) failed.Add(Config.Hotkeys.QuickBar);
        foreach (var keys in HotkeyParser.SplitList(Config.Hotkeys.Screenshot))
            if (!_hotkeys.Register(keys, StartCapture)) failed.Add(keys);
        // With spelling off the fix key isn't taken at all, so apps keep it (Ctrl+Shift+Z is redo in many).
        if (Config.Spelling.Enabled)
            foreach (var keys in HotkeyParser.SplitList(Config.Hotkeys.FixSpelling))
                if (!_hotkeys.Register(keys, FixSpellingOrScreenshot)) failed.Add(keys);
        foreach (var keys in HotkeyParser.SplitList(Config.Hotkeys.Record))
            if (!_hotkeys.Register(keys, ToggleRecording)) failed.Add(keys);
        _doubleTap ??= new DoubleTapWatcher(ToggleFromHotkey);
        if (!_doubleTap.Configure(Config.Hotkeys.DoubleTap)) failed.Add($"double-tap {Config.Hotkeys.DoubleTap}");
        if (failed.Count > 0)
            Notify("Hotkey not available", $"{string.Join(", ", failed)} is invalid or used by another app. Change it in settings.");
        UpdatePanelTexts();
    }

    private string QuickBarKeys =>
        DoubleTapDetector.KeysFor(Config.Hotkeys.DoubleTap).Length > 0
            ? $"{Config.Hotkeys.DoubleTap} {Config.Hotkeys.DoubleTap} or {Config.Hotkeys.QuickBar}"
            : Config.Hotkeys.QuickBar;

    private string PanelHint =>
        $"{QuickBarKeys} quick bar · {string.Join(" / ", HotkeyParser.SplitList(Config.Hotkeys.Screenshot))} screenshot · {Config.Hotkeys.Record} record" + (Config.Spelling.Enabled ? $" · {Config.Hotkeys.FixSpelling} spelling" : "");

    private SystemMonitor? _monitor;
    private readonly DispatcherTimer _usageTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _sampling;

    /// <summary>CPU | Memory | GPU in the panel footer, every 2 s while the panel is on screen. Read off the UI thread.</summary>
    private void StartUsageMeters()
    {
        _usageTimer.Tick += (_, _) => SampleUsage(onlyIfShown: true);
        _usageTimer.Start();
        // As the panel opens: numbers at once, not 2 s later.
        _panel!.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) SampleUsage(onlyIfShown: true);
        };
        SampleUsage(onlyIfShown: false); // a first reading now, so CPU has something to compare with later
    }

    private async void SampleUsage(bool onlyIfShown)
    {
        if (_sampling || _panel is not { } panel || (onlyIfShown && !panel.IsVisible)) return;
        _sampling = true;
        try
        {
            var first = _monitor is null;
            var sample = await System.Threading.Tasks.Task.Run(() => (_monitor ??= new SystemMonitor()).Sample());
            if (!first) panel.ShowUsage(sample); // the very first CPU figure has no earlier reading to compare with
            else Log.Info("usage meters: started");
            if (_monitor is not null && !_usageLogged && !first)
            {
                _usageLogged = true;
                Log.Info("usage meters: " + SystemUsage.Describe(sample).Replace('\n', ' '));
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            _usageTimer.Stop(); // don't fill the log every 2 s
        }
        finally
        {
            _sampling = false;
        }
    }

    private bool _usageLogged;

    private void UpdatePanelTexts()
    {
        _panel?.SetTexts(
            PanelHint,
            "Add projects, folders, apps and clocks with the gear button");
        Theme.Apply(Config.Appearance);
        _quick?.ApplyAppearance(Config.Appearance);
        _panel?.ApplyAppearance(Config.Appearance);
    }

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Quick bar", null, (_, _) => _quick?.ShowAtCursor());
        menu.Items.Add("Show panel", null, (_, _) => ShowPanelInFront());
        menu.Items.Add("Screenshot at cursor", null, (_, _) => StartCapture());
        var record = new Forms.ToolStripMenuItem("Record screen", null, (_, _) => ToggleRecording());
        menu.Items.Add(record);
        var fixItem = new Forms.ToolStripMenuItem("Fix spelling", null, (_, _) => FixSpellingFromTile());
        menu.Items.Add(fixItem);
        menu.Opening += (_, _) => fixItem.Visible = Config.Spelling.Enabled;
        menu.Items.Add("Lock PC", null, (_, _) => LockPc());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        var autostart = new Forms.ToolStripMenuItem("Start with Windows") { Checked = IsAutostartOn(), CheckOnClick = true };
        autostart.CheckedChanged += (_, _) =>
        {
            if (autostart.Checked != IsAutostartOn()) SetAutostart(autostart.Checked);
        };
        menu.Items.Add(autostart);
        menu.Opening += (_, _) =>
        {
            autostart.Checked = IsAutostartOn(); // the settings window can change it too
            record.Text = IsRecording ? "Stop recording" : "Record screen";
        };
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Application.Current.Shutdown());

        _tray = new Forms.NotifyIcon
        {
            Icon = TrayIconFactory.Create(),
            Text = "WinSpace",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowPanelInFront();
        };
    }

    private static bool IsAutostartOn()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("WinSpace") is string;
    }

    private void SetAutostart(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) key.SetValue("WinSpace", $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue("WinSpace", throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Notify("Could not change start-up setting", ex.Message);
        }
    }

    private void WatchConfig()
    {
        var dir = Path.GetDirectoryName(ConfigPath)!;
        _watcher = new FileSystemWatcher(dir, Path.GetFileName(ConfigPath))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true,
        };
        _reloadDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _reloadDebounce.Tick += (_, _) =>
        {
            _reloadDebounce.Stop();
            Reload();
        };
        FileSystemEventHandler changed = (_, _) => Application.Current.Dispatcher.BeginInvoke(() =>
        {
            _reloadDebounce.Stop();
            _reloadDebounce.Start();
        });
        _watcher.Changed += changed;
        _watcher.Created += changed;
        _watcher.Renamed += (s, e) => changed(s, e);
    }

    public void Notify(string title, string text)
    {
        if (_tray is null) return;
        _tray.BalloonTipTitle = title;
        _tray.BalloonTipText = string.IsNullOrWhiteSpace(text) ? " " : text;
        _tray.ShowBalloonTip(2500);
    }

    // ---------------------------------------------------------------- typing self-test

    /// <summary>
    /// Types <paramref name="text"/> into the quick bar's search, one key every <paramref name="gapMs"/> ms, with your real
    /// settings and search sources, and logs how long the window was busy (keys waiting, longest frame gap). Logs no text.
    /// </summary>
    public void TypingTest(string text, int gapMs)
    {
        LoadConfig();
        var history = Path.Combine(Path.GetTempPath(), "winspace-typing-history.json");
        File.Copy(Path.Combine(ConfigStore.DefaultDirectory, "search-history.json"), history, true);
        _search = new SearchService(Dispatcher.CurrentDispatcher, () => Config, SavedSearchItems, history);
        _search.LoadNow();
        var quick = new QuickBarWindow(this) { Left = 200, Top = 200 };
        quick.Show();
        quick.OpenMenu(quick.ProjectsButton, "Projects & folders", MenuEntries);
        PumpFor(1500, () => false); // icons, first layout

        var gaps = new List<double>();
        var last = Stopwatch.StartNew();
        EventHandler onFrame = (_, _) => { gaps.Add(last.Elapsed.TotalMilliseconds); last.Restart(); };

        foreach (var round in new[] { "warm", "measured" })
        {
            quick.MenuSearch.Text = "";
            PumpFor(800, () => false);
            gaps.Clear();
            QuickBarWindow.FilterTimes.Clear();
            var late = new List<double>();
            var handler = new List<double>();
            System.Windows.Media.CompositionTarget.Rendering += onFrame;
            last.Restart();
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < text.Length; i++)
            {
                // A key is due every gapMs: how late it gets handled is how long you'd wait to see it.
                var due = (i + 1) * gapMs;
                PumpFor(Math.Max(0, due - (int)clock.ElapsedMilliseconds), () => false);
                late.Add(Math.Max(0, clock.ElapsedMilliseconds - due));
                var sw = Stopwatch.StartNew();
                quick.MenuSearch.Text += text[i];
                handler.Add(sw.Elapsed.TotalMilliseconds);
            }
            PumpFor(2000, () => false); // let slower results and icons land
            System.Windows.Media.CompositionTarget.Rendering -= onFrame;
            static string S(List<double> v) => v.Count == 0 ? "-" : $"avg {v.Average():0} ms, max {v.Max():0} ms";
            Log.Info($"typing test ({round}, {text.Length} keys, every {gapMs} ms): key handler {S(handler)}; key late {S(late)}; search updates {QuickBarWindow.FilterTimes.Count}: {S(QuickBarWindow.FilterTimes)}; " +
                     $"frame gaps over 50 ms: {gaps.Count(g => g > 50)}, longest {(gaps.Count > 0 ? gaps.Max() : 0):0} ms");
        }
        quick.Close();
    }

    // ---------------------------------------------------------------- snapshot mode (for checking the look)

    /// <summary>
    /// Renders the windows to PNGs. By default with made-up demo settings (for docs/, safe to publish);
    /// <paramref name="real"/> uses your own settings, folders, git repos and search, for checking the look privately.
    /// </summary>
    public void RenderSnapshots(string folder, bool real = false, bool light = false)
    {
        Directory.CreateDirectory(folder);
        _demo = !real;
        CodeIcon.Demo = _demo;
        LoadConfig();
        Theme.ApplyForSnapshot(dark: !light);
        // A throwaway history so snapshots never touch your real one.
        var history = Path.Combine(Path.GetTempPath(), real ? "winspace-snapshot-history.json" : "winspace-demo-history.json");
        if (!real) File.Delete(history);
        _search = new SearchService(Dispatcher.CurrentDispatcher, () => Config, SavedSearchItems, history);
        if (!real) _search.UseDemoSources(DemoConfig.SearchApps(), DemoConfig.SearchRecent());
        var quick = new QuickBarWindow(this);
        var panel = new PanelWindow(this);
        panel.SetTexts(PanelHint,
            "Add projects, folders, apps and clocks with the gear button");
        panel.ShowUsage(new UsageSample(23, 13UL << 30, 32UL << 30, 71)); // fixed numbers: one of each colour
        _gitWatcher?.CheckNow(); // real git marks in --real pictures (demo ones are set already)
        var quickPng = Path.Combine(folder, "quickbar.png");
        SnapshotRenderer.Render(quick.Root, double.PositiveInfinity, quickPng, framed: true);
        quick.OpenMenu(quick.ProjectsButton, "Projects & folders", MenuEntries);
        SnapshotRenderer.Render(quick.Root, double.PositiveInfinity, Path.Combine(folder, "quickbar-menu.png"), framed: true);

        // PC-wide search: time each stage, then picture the result.
        if (_search is not null && real)
        {
            var load = Stopwatch.StartNew();
            _search.LoadNow();
            Log.Info($"search timing: fast sources loaded in {load.ElapsedMilliseconds} ms");
            var build = Stopwatch.StartNew();
            _search.Local.BuildNow();
            Log.Info($"search timing: own index built in {build.ElapsedMilliseconds} ms ({_search.Local.Current.Count:N0} entries)");
            foreach (var q in new[] { "sl", "rep", "do", "*.pdf", "report*2024" })
            {
                var sw = Stopwatch.StartNew();
                long first = -1, last = -1;
                var top = "";
                _search.Search(q, (rows, pending) =>
                {
                    if (first < 0) first = sw.ElapsedMilliseconds;
                    if (!pending)
                    {
                        last = sw.ElapsedMilliseconds;
                        top = $"{rows.Count} rows; " + string.Join(" | ", rows.Take(4).Select(r => r.Result.Item.Path));
                    }
                });
                PumpFor(1500, () => last >= 0);
                Log.Info($"search timing: \"{q}\" instant results {first} ms, all results {last} ms: {top}");
            }
        }
        if (_search is not null)
        {
            quick.TypeInMenu("rep");
            PumpFor(1500, () => false);
            SnapshotRenderer.Render(quick.Root, double.PositiveInfinity, Path.Combine(folder, "quickbar-search.png"), framed: true);
            quick.PlaceMenuForSnapshot(true);
            SnapshotRenderer.Render(quick.Root, double.PositiveInfinity, Path.Combine(folder, "quickbar-search-above.png"), framed: true);
            quick.PlaceMenuForSnapshot(false);
            quick.TypeInMenu("");
        }

        // Use the quick bar picture as a stand-in "last screenshot" for the panel and editor previews.
        Recent.Clear();
        Recent.Add(MakeMediaRow(new MediaFile(quickPng, DateTime.UtcNow, false), DateTime.UtcNow));
        var sampleVideo = real ? ScreenshotStore.Latest(RecordingFolder, "*.mp4") : null; // your recordings stay out of docs
        if (sampleVideo is not null)
            Recent.Insert(0, MakeMediaRow(new MediaFile(sampleVideo, DateTime.UtcNow, true), DateTime.UtcNow));
        Raise(nameof(HasRecent));
        SnapshotRenderer.Render((FrameworkElement)panel.Content, panel.Width, Path.Combine(folder, "panel.png"), framed: true);

        {
            var choices = RecordChoices().Select(c => c with { Pick = () => { } }).ToList();
            if (choices.All(c => c.Label != "Last area"))
                choices.Insert(1, new RecordChoice("\uE81C", "Last area", "1280 × 720, the box you drew last time", System.Windows.Input.Key.L, () => { }));
            SnapshotRenderer.Render((FrameworkElement)new RecordModeMenu(choices).Content, double.PositiveInfinity, Path.Combine(folder, "record-menu.png"));
        }

        var editor = new ScreenshotEditor(this, quickPng);
        SnapshotRenderer.Render((FrameworkElement)editor.Content, 1000, Path.Combine(folder, "editor.png"));

        SnapshotRenderer.Render(ChoicePopup.ContentForSnapshot("fomr", new[] { "from", "form" }), double.PositiveInfinity, Path.Combine(folder, "spelling-popup.png"));
        SnapshotRenderer.Render(HoverPopup.ContentForSnapshot(new WordIssue(0, 4, "tset", Verdict.Choose, null, new[] { "test", "set", "tet" }, "dictionary")),
            double.PositiveInfinity, Path.Combine(folder, "hover-popup.png"));
        {
            const string sample = "Thsi is a apple adn i cas see it from hear.";
            var review = ReviewModel.Build(sample,
                new[]
                {
                    new WordIssue(0, 4, "Thsi", Verdict.Fixed, "This", new[] { "This" }, "s"),
                    new WordIssue(16, 3, "adn", Verdict.Fixed, "and", new[] { "and" }, "s"),
                    new WordIssue(22, 3, "cas", Verdict.Choose, null, new[] { "can", "car", "was" }, "s"),
                },
                new[]
                {
                    new GrammarFinding(8, 1, "Use “an” before a word that starts with a vowel sound.", new[] { "an" }),
                    new GrammarFinding(20, 1, "The word “I” should always be capitalised.", new[] { "I" }),
                    new GrammarFinding(38, 4, "Did you mean “here”?", new[] { "here" }),
                });
            SnapshotRenderer.Render(ReviewCard.ContentForSnapshot(review), double.PositiveInfinity, Path.Combine(folder, "review-card.png"));
            review.Items[2].Selected = 0; // "can"
            review.Rewrite = "This is an apple, and I can see it from here.";
            SnapshotRenderer.Render(ReviewCard.ContentForSnapshot(review), double.PositiveInfinity, Path.Combine(folder, "review-improved.png"));
            SnapshotRenderer.Render(FieldBadge.SnapshotRow(), double.PositiveInfinity, Path.Combine(folder, "badges.png"));
        }
        {
            var settings = new SettingsWindow(new SettingsHost(() => Config, _ => { }, () => false, _ => { }, _ => { }, () => { }));
            foreach (var (section, file) in new[]
                     {
                         ("General", "settings-general.png"), ("Appearance", "settings-appearance.png"), ("Shortcuts", "settings-shortcuts.png"), ("Apps & folders", "settings-apps.png"),
                         ("Clocks", "settings-clocks.png"), ("Screenshots", "settings-screenshots.png"), ("Recording", "settings-recording.png"), ("Spelling & grammar", "settings-spelling.png"),
                     })
            {
                var content = settings.RenderSection(section);
                content.Width = settings.Width;
                content.Height = settings.Height;
                SnapshotRenderer.Render(content, settings.Width, Path.Combine(folder, file), framed: true);
            }
            var app = Config.Items.FirstOrDefault(i => i.Kind == ItemKind.App) ?? new LaunchItem { Kind = ItemKind.App, Name = "App" };
            SnapshotRenderer.Render(settings.ItemDialogForSnapshot(app, adding: false), double.PositiveInfinity, Path.Combine(folder, "settings-apps-edit.png"));
            SnapshotRenderer.Render(settings.ItemDialogForSnapshot(new LaunchItem { Kind = ItemKind.Folder, Name = "New folder" }, adding: true),
                double.PositiveInfinity, Path.Combine(folder, "settings-apps-add.png"));
        }

        using (var icon = TrayIconFactory.Draw(128)) icon.Save(Path.Combine(folder, "icon-128.png"));
        using (var icon = TrayIconFactory.Draw(32)) icon.Save(Path.Combine(folder, "icon-32.png"));
        using (var icon = TrayIconFactory.Draw(16)) icon.Save(Path.Combine(folder, "icon-16.png"));

        quick.Close();
        panel.Close();
    }
}
