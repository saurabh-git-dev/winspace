using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WinSpace.Core;

namespace WinSpace;

/// <summary>What the settings window needs from the rest of WinSpace.</summary>
internal sealed record SettingsHost(
    Func<AppConfig> Current,
    Action<AppConfig> Save,
    Func<bool> IsAutostartOn,
    Action<bool> SetAutostart,
    Action<bool> PauseHotkeys,
    Action OpenFile,
    Action? ClearSearchHistory = null,
    Func<string>? IndexStatus = null,
    Action? RebuildIndex = null);

/// <summary>Every setting in one window, so the JSON file never needs editing by hand. Works on a copy until Save.</summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsHost _host;
    private AppConfig _c;
    private AppConfig _opened; // as the settings were when the window opened
    private List<string> _badTypos = new();
    private readonly Dictionary<string, Func<FrameworkElement>> _sections;
    private string _current = "General";
    private bool _autostart;

    internal SettingsWindow(SettingsHost host)
    {
        _host = host;
        _opened = ConfigCopy.Clone(host.Current());
        _c = ConfigCopy.Clone(_opened);
        _autostart = host.IsAutostartOn();
        InitializeComponent();
        Backdrop.Attach(this, BackdropKind.Mica, () => _opened.Appearance, captionButtons: true);

        _sections = new Dictionary<string, Func<FrameworkElement>>
        {
            ["General"] = General,
            ["Appearance"] = Appearance,
            ["Shortcuts"] = Shortcuts,
            ["Apps & folders"] = Items,
            ["Clocks"] = Clocks,
            ["Screenshots"] = Screenshots,
            ["Recording"] = Recording,
            ["Spelling & grammar"] = Spelling,
        };
        var glyphs = new[] { "\uE80F", "\uE790", "\uE765", "\uE8F1", "\uE823", "\uE722", "\uE714", "\uE8D2" };
        var i = 0;
        foreach (var name in _sections.Keys)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = glyphs[i++], Style = (Style)FindResource("IconText"), FontSize = 14, Margin = new Thickness(0, 0, 12, 0) });
            row.Children.Add(new TextBlock { Text = name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            var nav = new RadioButton { Style = (Style)FindResource("SNav"), Content = row, GroupName = "nav", IsChecked = name == _current, Tag = name };
            nav.Checked += (_, _) => Show((string)nav.Tag);
            Nav.Children.Add(nav);
        }
        Show(_current);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Keyboard.FocusedElement is not TextBox { IsReadOnly: true }) Close();
            else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) Save();
            else return;
            e.Handled = true;
        };
        // While this window is in front, WinSpace's own shortcuts are paused so they can be typed into the shortcut boxes.
        Activated += (_, _) => _host.PauseHotkeys(true);
        Deactivated += (_, _) => _host.PauseHotkeys(false);
        Closed += (_, _) => _host.PauseHotkeys(false);
    }

    /// <summary>For snapshot mode: the window's content showing one section.</summary>
    internal FrameworkElement RenderSection(string name)
    {
        foreach (RadioButton nav in Nav.Children) nav.IsChecked = (string)nav.Tag == name;
        Show(name);
        return (FrameworkElement)Content;
    }

    private void Show(string name)
    {
        _current = name;
        Host.Content = _sections[name]();
        Scroller.ScrollToTop();
    }

    /// <summary>Redraws the current section where it was scrolled to.</summary>
    private void Refresh()
    {
        var offset = Scroller.VerticalOffset;
        Host.Content = _sections[_current]();
        Scroller.UpdateLayout();
        Scroller.ScrollToVerticalOffset(offset);
    }

    // ------------------------------------------------------------------ sections

    private FrameworkElement General() => Page("General", "How WinSpace starts and shows itself.",
        Card(
            Row("Start with Windows", "Open WinSpace in the tray when you sign in.",
                Switch(_autostart, v => _autostart = v)),
            Row("Keep the panel on the desktop", "Show the expanded panel behind your windows, visible on the desktop.",
                Switch(_c.ShowPanelOnDesktop, v => _c.ShowPanelOnDesktop = v)),
            Row("Projects & folders menu on the quick bar", "One button listing every project and folder, groups kept together (instead of separate icons). Start typing on the bar to search.",
                Switch(_c.QuickBarMenus, v => _c.QuickBarMenus = v)),
            Row("24-hour clocks", "Off shows 1:30 PM style times.",
                Switch(_c.Use24HourClock, v => _c.Use24HourClock = v))),
        Card(
            Row("Search files and folders on this PC", "Uses Windows' search index (your user folders by default). Apps and your saved items are always searched.",
                Switch(_c.Search.Files, v => _c.Search.Files = v)),
            Row("WinSpace's own index of other drives", (_host.IndexStatus?.Invoke() ?? "") +
                    " Covers every drive except the Windows one, plus the folders below. Fast, and kept up to date in the background.",
                Switch(_c.Search.OwnIndex, v => _c.Search.OwnIndex = v)),
            Row("Rebuild the index", "Normally automatic: every few hours, and a few minutes after files change.",
                Pill("Rebuild now", () =>
                {
                    _host.RebuildIndex?.Invoke();
                    SetStatus("Rebuilding the index in the background…", error: false);
                })),
            Row("Search history", "What you pick is remembered, with what you typed, to put it first next time. Kept only on this PC.",
                Pill("Clear history", () =>
                {
                    _host.ClearSearchHistory?.Invoke();
                    SetStatus("Search history cleared.", error: false);
                })),
            Row("Index more folders", "Folders must be in Windows' search index for their files to show up.",
                Pill("Open Windows search settings", () =>
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:cortana-windowssearch") { UseShellExecute = true })?.Dispose()))),
        Section("More folders to search", "Your user folders, saved projects and folders, and other drives are searched already. Add others here, one per line (for example a folder on the Windows drive like C:\\Work). Tip: wildcards work in search, like *.pdf or report*2024."),
        TextArea(LineLists.FormatWords(_c.Search.Folders), v => _c.Search.Folders = LineLists.ParseWords(v), 70),
        Note("Changes apply when you press Save. Settings live in %USERPROFILE%\\.winspace\\settings.json."));

    private FrameworkElement Shortcuts()
    {
        var shots = HotkeyParser.SplitList(_c.Hotkeys.Screenshot).ToList();
        string Shot(int i) => i < shots.Count ? shots[i] : "";
        void SetShot(int i, string v)
        {
            while (shots.Count <= i) shots.Add("");
            shots[i] = v;
            _c.Hotkeys.Screenshot = string.Join(", ", shots.Where(s => s.Length > 0));
        }

        return Page("Shortcuts", "Click a box, then press the keys you want. Backspace clears it.",
            Card(
                Row("Double tap to open the quick bar", "Tap the key twice quickly. Do it again for the full panel.",
                    Choice(new[] { ("Ctrl", "Ctrl"), ("LeftAlt", "Left Alt"), ("Shift", "Shift"), ("Off", "Off") }, _c.Hotkeys.DoubleTap, v => _c.Hotkeys.DoubleTap = v)),
                Row("Quick bar shortcut", "Works as well as the double tap.",
                    KeyBox(_c.Hotkeys.QuickBar, v => _c.Hotkeys.QuickBar = v)),
                Row("Screenshot at the cursor", "Two shortcuts; both do the same.",
                    Horizontal(KeyBox(Shot(0), v => SetShot(0, v)), KeyBox(Shot(1), v => SetShot(1, v)))),
                Row("Fix spelling", "In a text box: fixes the selection or last word. Elsewhere: screenshot (see Spelling).",
                    KeyBox(_c.Hotkeys.FixSpelling, v => _c.Hotkeys.FixSpelling = v)),
                Row("Record screen", "Pick a display or area and record. Press again to stop.",
                    KeyBox(_c.Hotkeys.Record, v => _c.Hotkeys.Record = v))),
            Note("Shortcuts need Ctrl, Alt, Shift or Win plus a letter, number, F-key or `. While this window is open, WinSpace's shortcuts are paused."));
    }

    private FrameworkElement Items()
    {
        var list = new StackPanel();
        for (var i = 0; i < _c.Items.Count; i++)
        {
            var index = i;
            var item = _c.Items[i];
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = TypeIcon(item);
            icon.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(icon);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(item.Name) ? "(no name)" : item.Name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.Path) ? "choose a path" : item.Path, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = string.IsNullOrWhiteSpace(item.Path) ? Brushes.Salmon : (Brush)FindResource("SubtleTextBrush"),
            });
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            var tags = new List<string>();
            if (item.OnQuickBar) tags.Add("quick bar");
            if (!string.IsNullOrWhiteSpace(item.Group)) tags.Add(item.Group!);
            var tag = new TextBlock { Text = string.Join(" · ", tags), FontSize = 11, Foreground = (Brush)FindResource("SubtleTextBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(tag, 2);
            row.Children.Add(tag);

            // Click the row to edit it in a dialog; small buttons on the right reorder or remove.
            var button = new Button
            {
                Style = (Style)FindResource("FlatButton"), Padding = new Thickness(10, 7, 10, 7), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = row, ToolTip = "Edit",
            };
            button.Click += (_, _) => OpenItemDialog(index);

            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition());
            for (var c = 0; c < 4; c++) line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var cells = new FrameworkElement[]
            {
                button,
                IconButton("\uE70F", "Edit", () => OpenItemDialog(index)),
                IconButton("\uE70E", "Move up", () => Move(index, -1)),
                IconButton("\uE70D", "Move down", () => Move(index, 1)),
                IconButton("\uE74D", "Remove", () => { _c.Items.RemoveAt(index); Refresh(); }),
            };
            for (var c = 0; c < cells.Length; c++)
            {
                cells[c].VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(cells[c], c);
                line.Children.Add(cells[c]);
            }
            list.Children.Add(line);
        }
        if (_c.Items.Count == 0) list.Children.Add(Note("Nothing here yet. Add a folder, app or web link."));

        var toolbar = Horizontal(
            KindPill(ItemKind.Folder, "Folder", () => OpenItemDialog(-1, ItemKind.Folder)),
            KindPill(ItemKind.App, "App", () => OpenItemDialog(-1, ItemKind.App)),
            KindPill(ItemKind.Url, "Web link", () => OpenItemDialog(-1, ItemKind.Url)));
        toolbar.Margin = new Thickness(0, 0, 0, 10);

        return Page("Apps & folders", "What the quick bar and panel open. Click one to edit it.", toolbar, Card(list));

        void Move(int index, int by)
        {
            var to = index + by;
            if (to < 0 || to >= _c.Items.Count) return;
            (_c.Items[index], _c.Items[to]) = (_c.Items[to], _c.Items[index]);
            Refresh();
        }
    }

    private static LaunchItem CopyOf(LaunchItem item) =>
        System.Text.Json.JsonSerializer.Deserialize<LaunchItem>(System.Text.Json.JsonSerializer.Serialize(item, ConfigStore.Options), ConfigStore.Options)!;

    private static LaunchItem NewItem(ItemKind kind) => new()
    {
        Kind = kind,
        Name = kind switch { ItemKind.Project => "New project", ItemKind.Folder => "New folder", ItemKind.App => "New app", _ => "New link" },
        StartMinimized = kind == ItemKind.App,
    };

    /// <summary>
    /// Add (index -1) or edit an item in its own dialog. It works on a copy: Add/Save puts it in the list and
    /// saves the settings, Cancel or Esc leaves everything as it was.
    /// </summary>
    private void OpenItemDialog(int index, ItemKind kind = ItemKind.App)
    {
        var adding = index < 0 || index >= _c.Items.Count;
        var draft = adding ? NewItem(kind) : CopyOf(_c.Items[index]);
        var dialog = BuildItemDialog(draft, adding, out var error);
        dialog.Owner = this;

        void Commit()
        {
            Keyboard.ClearFocus();
            var problem = string.IsNullOrWhiteSpace(draft.Name) ? "Give it a name."
                : string.IsNullOrWhiteSpace(draft.Path) ? (draft.Kind == ItemKind.Url ? "Enter a web address." : "Choose a path.")
                : null;
            if (problem is not null)
            {
                error.Text = problem;
                return;
            }
            if (adding) _c.Items.Add(draft);
            else _c.Items[index] = draft;
            dialog.DialogResult = true;
        }

        dialog.Tag = (Action)Commit;
        if (dialog.ShowDialog() == true)
        {
            Refresh();
            Save(); // the dialog's Add/Save applies at once, like the main Save
            if (Status.Foreground == Brushes.Salmon) return; // something else on another page needs fixing first
            SetStatus(adding ? $"Added {draft.Name}." : $"Saved {draft.Name}.", error: false);
        }
    }

    /// <summary>The dialog window itself, styled like the settings window. Its Tag holds the Save action.</summary>
    private Window BuildItemDialog(LaunchItem draft, bool adding, out TextBlock error)
    {
        var dialog = new Window
        {
            Title = adding ? "Add" : "Edit", Width = 700, SizeToContent = SizeToContent.Height, MaxHeight = 760,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            FontFamily = (FontFamily)FindResource("UiFont"), Foreground = (Brush)FindResource("TextBrush"),
        };
        var host = new ContentControl();
        var errorText = new TextBlock { Foreground = Brushes.Salmon, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        error = errorText;

        var title = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var titleIcon = new ContentControl { Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        void Rebuild()
        {
            title.Text = (adding ? "Add " : "Edit ") + draft.Kind switch
            {
                ItemKind.Project => "project",
                ItemKind.Folder => "folder",
                ItemKind.App => "app",
                _ => "web link",
            };
            titleIcon.Content = TypeIcon(draft);
            host.Content = ItemEditor(draft, Rebuild, dialog);
        }
        Rebuild();

        var header = new DockPanel { Margin = new Thickness(20, 16, 12, 6), Background = Brushes.Transparent };
        var close = new Button
        {
            Style = (Style)FindResource("FlatButton"), Width = 32, Height = 30, ToolTip = "Cancel (Esc)",
            Content = new TextBlock { Text = "\uE8BB", Style = (Style)FindResource("IconText"), FontSize = 11 },
        };
        close.Click += (_, _) => dialog.DialogResult = false;
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(titleIcon);
        header.Children.Add(title);
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) dialog.DragMove();
        };

        var cancel = Pill("Cancel", () => dialog.DialogResult = false);
        var save = new Button { Style = (Style)FindResource("SAccent"), Content = adding ? "Add" : "Save", Margin = new Thickness(6, 0, 0, 0) };
        save.Click += (_, _) => ((Action)dialog.Tag)();
        var footer = new DockPanel { Margin = new Thickness(20, 4, 20, 16) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(errorText);

        var layout = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(header);
        layout.Children.Add(footer);
        layout.Children.Add(new ScrollViewer
        {
            Content = host, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(20, 0, 20, 0),
        });

        dialog.Content = new Border
        {
            Margin = new Thickness(12), CornerRadius = new CornerRadius(12), Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("StrokeBrush"), BorderThickness = new Thickness(1), Effect = (System.Windows.Media.Effects.Effect)FindResource("PanelShadow"),
            Child = layout,
        };
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) dialog.DialogResult = false;
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) ((Action)dialog.Tag)();
            else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) ((Action)dialog.Tag)();
            else return;
            e.Handled = true;
        };
        return dialog;
    }

    /// <summary>For snapshot mode: the Add/Edit dialog's content for one item.</summary>
    internal FrameworkElement ItemDialogForSnapshot(LaunchItem item, bool adding)
    {
        var dialog = BuildItemDialog(CopyOf(item), adding, out _);
        var content = (FrameworkElement)dialog.Content;
        dialog.Content = null;
        content.Width = 700;
        return content;
    }

    private FrameworkElement ItemEditor(LaunchItem item, Action Refresh, Window owner)
    {
        var pathBox = Field(item.Path, v => item.Path = v, 290);
        FrameworkElement browse = item.Kind switch
        {
            ItemKind.Project or ItemKind.Folder => Pill("Browse…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder" };
                if (dlg.ShowDialog(owner) == true)
                {
                    item.Path = dlg.FolderName;
                    if (item.Name.StartsWith("New ")) item.Name = System.IO.Path.GetFileName(dlg.FolderName.TrimEnd('\\'));
                    Refresh();
                }
            }),
            ItemKind.App => Pill("Browse…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choose an app", Filter = "Apps and shortcuts|*.exe;*.lnk;*.bat;*.cmd|All files|*.*" };
                if (dlg.ShowDialog(owner) == true)
                {
                    item.Path = dlg.FileName;
                    if (item.Name.StartsWith("New ")) item.Name = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
                    Refresh();
                }
            }),
            _ => new Border(),
        };

        var rows = new List<FrameworkElement>
        {
            Row("Type", null, KindChoice(item.Kind, k => { item.Kind = k; Refresh(); })),
            Row("Name", null, Field(item.Name, v => item.Name = v, 290)),
            Row(item.Kind == ItemKind.Url ? "Web address" : "Path", item.Kind == ItemKind.App ? "An .exe or shortcut. %LOCALAPPDATA% style paths work." : null,
                Horizontal(pathBox, browse)),
            Row("Show on the quick bar",
                item.Kind is ItemKind.Project or ItemKind.Folder && _c.QuickBarMenus
                    ? "Projects and folders are in the quick bar's menus; this only applies if the menus are off (General)."
                    : "Always listed in the panel; this also puts it on the quick bar.",
                Switch(item.OnQuickBar, v => item.OnQuickBar = v)),
            Row("Group", "Items with the same group sit together as one row of icons, like Terminals.", Field(item.Group ?? "", v => item.Group = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), 200)),
        };
        if (item.Kind == ItemKind.Folder)
        {
            var repo = CodeIcon.IsRepo(item.Path);
            rows.Insert(3, Row("Open as code",
                repo ? "It's a git repository, so it opens in VS Code anyway."
                     : "Open it in VS Code instead of Explorer. Git repositories do this by themselves.",
                LockedIf(repo, Switch(item.Code || repo, v => { item.Code = v; Refresh(); }))));
        }
        if (item.Kind == ItemKind.App)
        {
            rows.Add(Row("Arguments", null, Field(item.Arguments ?? "", v => item.Arguments = string.IsNullOrWhiteSpace(v) ? null : v, 290)));
            rows.Add(Row("Process name", "For the green running dot, if it differs from the file name (e.g. “Docker Desktop”).",
                Field(item.ProcessName ?? "", v => item.ProcessName = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), 200)));
            rows.Add(Row("Start in the background", "Start minimised.", Switch(item.StartMinimized, v => item.StartMinimized = v)));
            rows.Add(Row("Always open a new window", "Instead of switching to the running one (useful for terminals).", Switch(item.NewWindow, v => item.NewWindow = v)));
        }
        return Card(rows.ToArray());
    }

    private static FrameworkElement LockedIf(bool locked, FrameworkElement control)
    {
        control.IsEnabled = !locked;
        return control;
    }

    private FrameworkElement Clocks()
    {
        var zones = new List<(string Id, string Name)> { ("Local", "This PC's time"), ("UTC", "UTC") };
        zones.AddRange(TimeZoneInfo.GetSystemTimeZones().Select(z => (z.Id, z.DisplayName)));

        var rows = new List<FrameworkElement>();
        var onBar = QuickBarClocks.Pick(_c.Clocks, AppController.IsLocalClock);
        for (var i = 0; i < _c.Clocks.Count; i++)
        {
            var index = i;
            var clock = _c.Clocks[i];
            var current = clock.TimeZoneId;
            if (!zones.Any(z => z.Id == current) && TimeZoneInfo.TryConvertIanaIdToWindowsId(current, out var win)) current = win;
            if (!zones.Any(z => z.Id == current)) zones.Add((current, current));
            // Name | time zone (takes the remaining width) | quick bar | up | down | remove — always fits the page.
            var line = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var c = 0; c < 4; c++) line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = Field(clock.Label, v => clock.Label = v, double.NaN);
            var combo = Combo(zones, current, v => clock.TimeZoneId = v, double.NaN);
            combo.Margin = new Thickness(6, 0, 6, 0);
            var bar = Switch(onBar.Contains(index), v => QuickBarClocks.Set(_c.Clocks, index, v, AppController.IsLocalClock));
            bar.ToolTip = "Show on the quick bar";
            bar.Margin = new Thickness(4, 0, 8, 0);
            var cells = new FrameworkElement[]
            {
                label, combo, bar,
                IconButton("\uE70E", "Move up", () => Swap(index, index - 1)),
                IconButton("\uE70D", "Move down", () => Swap(index, index + 1)),
                IconButton("\uE74D", "Remove", () => { _c.Clocks.RemoveAt(index); Refresh(); }),
            };
            for (var c = 0; c < cells.Length; c++)
            {
                Grid.SetColumn(cells[c], c);
                line.Children.Add(cells[c]);
            }
            rows.Add(line);
        }
        if (rows.Count == 0) rows.Add(Note("No clocks. Add one for each time zone you work with."));
        rows.Add(Horizontal(Pill("+ Add clock", () => { _c.Clocks.Add(new ClockConfig { Label = "New clock", TimeZoneId = "UTC" }); Refresh(); })));

        return Page("Clocks", "Shown at the top of the panel. Name each one, pick its time zone, and switch on the ones to show on the quick bar.",
            Card(rows.ToArray()),
            Card(Row("24-hour clocks", null, Switch(_c.Use24HourClock, v => _c.Use24HourClock = v))));

        void Swap(int a, int b)
        {
            if (b < 0 || b >= _c.Clocks.Count) return;
            (_c.Clocks[a], _c.Clocks[b]) = (_c.Clocks[b], _c.Clocks[a]);
            Refresh();
        }
    }

    private FrameworkElement Screenshots() => Page("Screenshots", "The box that appears around your cursor.",
        Card(
            Row("Box size", "Width × height in pixels when it opens. Scroll while it's open to resize.",
                Horizontal(Number(_c.Screenshot.Width, v => _c.Screenshot.Width = v, CaptureMath.MinSize, 8000), Label("×"),
                    Number(_c.Screenshot.Height, v => _c.Screenshot.Height = v, CaptureMath.MinSize, 8000))),
            Row("Copy to clipboard", "Ready to paste right after you click.", Switch(_c.Screenshot.CopyToClipboard, v => _c.Screenshot.CopyToClipboard = v)),
            Row("Show a card after each one", "It drops in at the top of the screen to edit, copy or find the picture, then goes away.",
                Switch(_c.Screenshot.ShowChip, v => _c.Screenshot.ShowChip = v)),
            Row("Save to", null, Horizontal(Field(_c.Screenshot.SaveFolder, v => _c.Screenshot.SaveFolder = v, 290), Pill("Browse…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Where to save screenshots" };
                if (dlg.ShowDialog(this) == true)
                {
                    _c.Screenshot.SaveFolder = dlg.FolderName;
                    Refresh();
                }
            }))),
            Row("Delete after", "Days to keep screenshots. 0 keeps them forever.",
                Horizontal(Number(_c.Screenshot.KeepDays, v => _c.Screenshot.KeepDays = v, 0, 3650), Label("days")))));

    private FrameworkElement Appearance()
    {
        var a = _c.Appearance;
        return Page("Appearance", "Where the quick bar opens, and the size and look of the bar and panel.",
            Section("Look", "Like Windows 11: its materials, light or dark mode and your accent colour."),
            Card(
                Row("Quick bar", "Dark stands out over any window. Auto follows Windows' app mode.",
                    Choice(Modes, a.QuickBarTheme.ToString(), v => a.QuickBarTheme = Enum.Parse<ColorMode>(v))),
                Row("Panel", "Also Settings and WinSpace's pop-ups. Auto follows Windows' app mode.",
                    Choice(Modes, a.PanelTheme.ToString(), v => a.PanelTheme = Enum.Parse<ColorMode>(v))),
                Row("Transparency", "Mica on the panel and settings, acrylic on the quick bar. Off: solid windows.",
                    Switch(a.Transparency, v => a.Transparency = v)),
                Row("Corners", "Drawn by Windows, like its own windows.",
                    Choice(new[] { ("8", "Round"), ("4", "Small"), ("0", "Square") }, a.CornerStyle() switch { WindowCorners.Square => "0", WindowCorners.Small => "4", _ => "8" }, v => a.CornerRadius = int.Parse(v)))),
            Section("Quick bar", "The bar you open with the quick bar keys."),
            Card(
                Row("Opens at", "Free: near the mouse, or where you dragged it when pinned. The others centre it on the display under the mouse.",
                    Choice(new[] { ("Free", "Free"), ("Center", "Center"), ("TopCenter", "Top"), ("BottomCenter", "Bottom") },
                        a.QuickBarSpot.ToString(), v => a.QuickBarSpot = Enum.Parse<QuickBarSpot>(v))),
                Row("Drag handle", "The grip on the left for moving the bar.", Switch(a.QuickBarDraggable, v => a.QuickBarDraggable = v)),
                Row("Size", $"{AppearanceConfig.MinScale}–{AppearanceConfig.MaxScale}% of normal.",
                    Horizontal(Number(a.QuickBarScale, v => a.QuickBarScale = v, AppearanceConfig.MinScale, AppearanceConfig.MaxScale), Label("%"))),
                Row("Search menu height", $"Most the menu grows to; longer lists scroll. Normal is {(int)MenuPlacement.Preferred}.",
                    Horizontal(Number(a.MenuHeight, v => a.MenuHeight = v, AppearanceConfig.MinMenuHeight, AppearanceConfig.MaxMenuHeight), Label("px")))),
            Section("Panel", "The expanded view with everything."),
            Card(
                Row("Width", $"{AppearanceConfig.MinPanelWidth}–{AppearanceConfig.MaxPanelWidth}. Normal is 640.",
                    Horizontal(Number(a.PanelWidth, v => a.PanelWidth = v, AppearanceConfig.MinPanelWidth, AppearanceConfig.MaxPanelWidth), Label("px"))),
                Row("Size", "Text and icons inside the panel.",
                    Horizontal(Number(a.PanelScale, v => a.PanelScale = v, AppearanceConfig.MinScale, AppearanceConfig.MaxScale), Label("%")))),
            Section("Reset", "Back to how WinSpace came."),
            Card(
                Row("Back to normal", "Puts every setting on this page back.", Pill("Reset", () =>
                {
                    _c.Appearance = new AppearanceConfig();
                    Refresh();
                }))),
            Note("Changes show after Save."));
    }

    private FrameworkElement Recording() => Page("Recording", $"Press {_c.Hotkeys.Record}, then click a display or drag an area. Press it again (or Stop on the timer) to finish.",
        Card(
            Row("Frames per second", "30 is smooth and small; 60 for fast motion.",
                Choice(new[] { ("15", "15"), ("30", "30"), ("60", "60") }, _c.Recording.Fps.ToString(), v => _c.Recording.Fps = int.Parse(v))),
            Row("Show the mouse pointer", null, Switch(_c.Recording.ShowCursor, v => _c.Recording.ShowCursor = v)),
            Row("Start with the microphone on", "Off: switch it on from the timer while recording.", Switch(_c.Recording.Microphone, v => _c.Recording.Microphone = v)),
            Row("Start with PC sound on", "What your speakers play. Off: switch it on from the timer.", Switch(_c.Recording.SystemSound, v => _c.Recording.SystemSound = v)),
            Row("Ask before turning on mic or PC sound", "Clicking the mic or sound button on the recording controls asks first. The question never shows in the recording.", Switch(_c.Recording.ConfirmSound, v => _c.Recording.ConfirmSound = v)),
            Row("Copy to clipboard", "The MP4 file, ready to paste into a chat or folder.", Switch(_c.Recording.CopyToClipboard, v => _c.Recording.CopyToClipboard = v)),
            Row("Show a card after each one", "It drops in at the top of the screen to play, copy or find the video, then goes away.",
                Switch(_c.Recording.ShowChip, v => _c.Recording.ShowChip = v)),
            Row("Save to", null, Horizontal(Field(_c.Recording.SaveFolder, v => _c.Recording.SaveFolder = v, 290), Pill("Browse…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Where to save recordings" };
                if (dlg.ShowDialog(this) == true)
                {
                    _c.Recording.SaveFolder = dlg.FolderName;
                    Refresh();
                }
            }))),
            Row("Delete after", "Days to keep recordings. 0 keeps them forever.",
                Horizontal(Number(_c.Recording.KeepDays, v => _c.Recording.KeepDays = v, 0, 3650), Label("days")))),
        Note("The timer has Pause, Stop, microphone and PC sound buttons. Recorded with Windows' own capture and encoders (your graphics card when it can)."));

    private FrameworkElement Spelling()
    {
        var s = _c.Spelling;
        var languages = new List<(string, string)> { ("en-US", "English (US)"), ("en-GB", "English (UK)"), ("en-AU", "English (Australia)"), ("en-CA", "English (Canada)"), ("en-IN", "English (India)") };
        if (!languages.Any(l => l.Item1 == s.Language)) languages.Add((s.Language, s.Language));

        var typos = TextArea(LineLists.FormatTypos(s.Typos), v => s.Typos = LineLists.ParseTypos(v, out _badTypos), 120);
        var master = Card(
            Row("Spelling & grammar", s.Enabled
                    ? "Hover fixes, the text-box badge, the fix key, grammar and Improve writing."
                    : "Off: no hover, no badge, no grammar helper, no writing model, and the fix key is left to other apps.",
                Switch(s.Enabled, v => { s.Enabled = v; Refresh(); })));
        var rest = new StackPanel { IsEnabled = s.Enabled, Opacity = s.Enabled ? 1 : 0.45 };
        foreach (var part in new FrameworkElement[]
        {
            Card(
                Row("Language", "For the Windows spell checker.", Combo(languages, s.Language, v => s.Language = v, 220)),
                Row("Grammar checks", "Uses Harper, offline: a/an, their/there, repeated words and more.", Switch(s.Grammar, v => s.Grammar = v)),
                Row("Improve writing", "An Improve button on the review card: a small model rewrites your text on this PC. Off: no button, and the model leaves memory.",
                    Switch(s.Improve, v => s.Improve = v)),
                Row("Keep the writing model loaded", "About 1.2 GB of memory while loaded, no CPU while idle. Longer means no 1-second wait to load it; Always loads it shortly after WinSpace starts.",
                    Combo(Writer.KeepChoices.Select(m => (m.ToString(), Writer.KeepLabel(m))).Append(Writer.KeepChoices.Contains(s.ImproveKeepMinutes) ? default : (s.ImproveKeepMinutes.ToString(), Writer.KeepLabel(s.ImproveKeepMinutes))).Where(o => o.Item1 is not null),
                        s.ImproveKeepMinutes.ToString(), v => s.ImproveKeepMinutes = int.Parse(v), 160)),
                Row("Writing model", LocalWriter.IsDownloaded ? $"Qwen2.5 1.5B, {Writer.SizeText}, downloaded." : LocalWriter.IsDownloading ? "Downloading…" : $"Not downloaded. The first Improve asks before downloading it ({Writer.SizeText}).",
                    LocalWriter.IsDownloaded ? Pill("Delete", () => { LocalWriter.Delete(); Refresh(); }) : new FrameworkElement()),
                Row("Badge on text boxes", "A small counter on the box you're typing in. Click it to review the whole box.", Switch(s.Badge, v => s.Badge = v)),
                Row("Hover suggestions", "Rest the mouse on a misspelled word to see fixes.", Horizontal(Switch(s.HoverCheck, v => s.HoverCheck = v),
                    Label("after"), Number(s.HoverDelayMs, v => s.HoverDelayMs = v, 250, 5000), Label("ms"))),
                Row("Fix key takes a screenshot outside text boxes", "Off: the fix key only ever fixes spelling.", Switch(s.ScreenshotWhenNoText, v => s.ScreenshotWhenNoText = v)),
                Row("Badge positions", $"Remembered for {s.BadgeOffsets.Count} app(s).", Pill("Reset", () => { s.BadgeOffsets.Clear(); Refresh(); }))),
            Section("Your typo fixes", "One per line, like  teh -> the. Applied before anything else."),
            typos,
            Section("Never change these words", "Names and tech words, one per line. “Add to dictionary” puts words here."),
            TextArea(LineLists.FormatWords(s.NeverChange), v => s.NeverChange = LineLists.ParseWords(v), 100),
            Section("Apps where spelling fixes are off", "Process names, one per line: terminals and password managers."),
            TextArea(LineLists.FormatWords(s.ExcludedApps), v => s.ExcludedApps = LineLists.ParseWords(v), 90),
            Section("Apps that always count as typing", "Editors that don't report their text to Windows (process names). The fix key always fixes spelling there; the badge and hover stay off."),
            TextArea(LineLists.FormatWords(s.TextApps), v => s.TextApps = LineLists.ParseWords(v), 70),
        }) rest.Children.Add(part);
        return Page("Spelling & grammar", "How WinSpace checks what you type.", master, rest);
    }

    // ------------------------------------------------------------------ building blocks

    private StackPanel Page(string title, string subtitle, params FrameworkElement[] children)
    {
        var page = new StackPanel();
        page.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold });
        page.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = (Brush)FindResource("SubtleTextBrush"), Margin = new Thickness(0, 2, 0, 14), TextWrapping = TextWrapping.Wrap });
        foreach (var c in children) page.Children.Add(c);
        return page;
    }

    private FrameworkElement Section(string title, string hint)
    {
        var s = new StackPanel { Margin = new Thickness(2, 16, 0, 6) };
        s.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold });
        s.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = (Brush)FindResource("SubtleTextBrush"), TextWrapping = TextWrapping.Wrap });
        return s;
    }

    private Border Card(params FrameworkElement[] rows)
    {
        var stack = new StackPanel();
        foreach (var r in rows) stack.Children.Add(r);
        return new Border
        {
            Background = (Brush)FindResource("CardBrush"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 8, 16, 8),
            Margin = new Thickness(0, 0, 0, 10),
            Child = stack,
        };
    }

    private FrameworkElement Row(string label, string? hint, FrameworkElement control)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 180 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(new TextBlock { Text = label, FontSize = 13 });
        if (hint is not null)
            text.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = (Brush)FindResource("SubtleTextBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        grid.Children.Add(text);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return grid;
    }

    private TextBlock Note(string text) => new()
    {
        Text = text, FontSize = 11, Foreground = (Brush)FindResource("SubtleTextBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 0, 4),
    };

    private TextBlock Label(string text) => new()
    {
        Text = text, FontSize = 12, Foreground = (Brush)FindResource("SubtleTextBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0),
    };

    private static StackPanel Horizontal(params FrameworkElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children)
        {
            if (c.Margin == default) c.Margin = new Thickness(0, 0, 6, 0);
            p.Children.Add(c);
        }
        return p;
    }

    private static StackPanel Stacked(StackPanel first, params FrameworkElement[] more)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        p.Children.Add(first);
        foreach (var m in more)
        {
            m.Margin = new Thickness(0, 6, 0, 0);
            p.Children.Add(m);
        }
        return p;
    }

    private CheckBox Switch(bool value, Action<bool> set)
    {
        var box = new CheckBox { Style = (Style)FindResource("SSwitch"), IsChecked = value };
        box.Checked += (_, _) => set(true);
        box.Unchecked += (_, _) => set(false);
        return box;
    }

    private TextBox Field(string value, Action<string> set, double width)
    {
        var box = new TextBox { Style = (Style)FindResource("SField"), Text = value, Width = width };
        box.TextChanged += (_, _) => set(box.Text);
        return box;
    }

    private TextBox Number(int value, Action<int> set, int min, int max)
    {
        var box = new TextBox { Style = (Style)FindResource("SField"), Text = value.ToString(), Width = 76 };
        box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        box.LostFocus += (_, _) =>
        {
            var n = int.TryParse(box.Text, out var v) ? Math.Clamp(v, min, max) : value;
            box.Text = n.ToString();
            set(n);
        };
        box.TextChanged += (_, _) =>
        {
            if (int.TryParse(box.Text, out var v) && v >= min && v <= max) set(v);
        };
        return box;
    }

    private TextBox TextArea(string value, Action<string> set, double height)
    {
        var box = new TextBox
        {
            Style = (Style)FindResource("SField"), Text = value, Height = height, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            Padding = new Thickness(8, 6, 8, 6), VerticalAlignment = VerticalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Cascadia Mono, Consolas"),
        };
        box.TextChanged += (_, _) => set(box.Text);
        return box;
    }

    private ComboBox Combo(IEnumerable<(string Value, string Text)> options, string current, Action<string> set, double width)
    {
        var combo = new ComboBox { Style = (Style)FindResource("SCombo"), Width = width };
        foreach (var (value, text) in options)
        {
            var item = new ComboBoxItem { Content = text, Tag = value };
            combo.Items.Add(item);
            if (value == current) combo.SelectedItem = item;
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: string v }) set(v);
        };
        return combo;
    }

    private FrameworkElement Choice(IEnumerable<(string Value, string Text)> options, string current, Action<string> set)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var group = Guid.NewGuid().ToString();
        foreach (var (value, text) in options)
        {
            var b = new RadioButton
            {
                Style = (Style)FindResource("ToolToggle"), GroupName = group, IsChecked = string.Equals(value, current, StringComparison.OrdinalIgnoreCase),
                Content = new TextBlock { Text = text, FontSize = 12 },
            };
            b.Checked += (_, _) => set(value);
            panel.Children.Add(b);
        }
        return panel;
    }

    /// <summary>Click, then press the shortcut. Backspace clears it, Esc leaves it as it was.</summary>
    private TextBox KeyBox(string value, Action<string> set)
    {
        var box = new TextBox { Style = (Style)FindResource("SField"), Text = value, Width = 160, IsReadOnly = true, IsReadOnlyCaretVisible = false };
        box.GotKeyboardFocus += (_, _) =>
        {
            box.Tag = box.Text;
            box.Text = "Press keys…";
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            if (box.Text == "Press keys…") box.Text = (string)(box.Tag ?? "");
        };
        box.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.Escape)
            {
                box.Text = (string)(box.Tag ?? "");
                Keyboard.ClearFocus();
                return;
            }
            if (key is Key.Back or Key.Delete)
            {
                box.Text = "";
                set("");
                return;
            }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            var name = HotkeyText.KeyName(KeyInterop.VirtualKeyFromKey(key));
            var mods = Keyboard.Modifiers;
            var win = Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin);
            if (name is null || (mods == ModifierKeys.None && !win))
            {
                box.Text = "Press keys…";
                SetStatus("Use Ctrl, Alt, Shift or Win with a letter, number, F-key or `.", error: true);
                return;
            }
            var text = HotkeyText.Format(mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Alt), mods.HasFlag(ModifierKeys.Shift), win, name);
            box.Text = text;
            box.Tag = text;
            set(text);
            SetStatus("", error: false);
            Keyboard.ClearFocus();
        };
        return box;
    }

    private Button Pill(string text, Action click)
    {
        var b = new Button { Style = (Style)FindResource("PillButton"), Content = new TextBlock { Text = text, FontSize = 12 } };
        b.Click += (_, _) => click();
        return b;
    }

    private Button IconButton(string glyph, string tip, Action click)
    {
        var b = new Button
        {
            Style = (Style)FindResource("FlatButton"), Width = 30, Height = 30, ToolTip = tip,
            Content = new TextBlock { Text = glyph, Style = (Style)FindResource("IconText"), FontSize = 12 },
        };
        b.Click += (_, _) => click();
        return b;
    }

    // Same glyphs and colours as the panel and quick bar.
    private static string KindGlyph(ItemKind kind, bool terminal = false) => kind switch
    {
        ItemKind.Project => Glyphs.Code,
        ItemKind.Folder => Glyphs.Folder,
        ItemKind.Url => Glyphs.Link,
        _ => terminal ? Glyphs.Terminal : Glyphs.App,
    };
    private static readonly (string, string)[] Modes = { ("Auto", "Auto"), ("Dark", "Dark"), ("Light", "Light") };

    private static Brush KindBrush(ItemKind kind) => kind switch
    {
        ItemKind.Project => Theme.Brush("ProjectGlyphBrush"),
        ItemKind.Folder => Theme.Brush("FolderGlyphBrush"),
        ItemKind.Url => Theme.Brush("LinkGlyphBrush"),
        _ => Theme.Brush("AppGlyphBrush"),
    };

    private TextBlock KindGlyphText(ItemKind kind, double size, bool terminal = false) => new()
    {
        Text = KindGlyph(kind, terminal), Style = (Style)FindResource("IconText"), FontSize = size, Foreground = KindBrush(kind),
    };

    /// <summary>The type's icon: VS Code's own for projects (when installed), otherwise the coloured glyph.</summary>
    private FrameworkElement KindIcon(ItemKind kind, double size, bool terminal = false)
    {
        if (kind == ItemKind.Project && CodeIcon.Get() is { } code)
            return new Image { Source = code, Width = size + 2, Height = size + 2, VerticalAlignment = VerticalAlignment.Center };
        return KindGlyphText(kind, size, terminal);
    }

    /// <summary>The item's own icon for apps (when the .exe is found), otherwise its coloured type icon.</summary>
    private FrameworkElement TypeIcon(LaunchItem item)
    {
        var box = new Grid { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center };
        ImageSource? image = null;
        if (item.Kind == ItemKind.App && !string.IsNullOrWhiteSpace(item.Path))
        {
            try
            {
                var resolved = LaunchPlanner.ResolveOnPath(LaunchPlanner.Expand(item.Path), LaunchPlanner.PathDirectories(), System.IO.File.Exists);
                if (resolved is not null && !resolved.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) image = AppController.IconFor(resolved);
            }
            catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or UnauthorizedAccessException)
            {
                // fall back to the glyph
            }
        }
        if (image is not null) box.Children.Add(new Image { Source = image, Width = 20, Height = 20 });
        else box.Children.Add(KindIcon(CodeIcon.KindOf(item), 16, item.NewWindow));
        return box;
    }

    /// <summary>"+ Project" style button with the type's icon.</summary>
    private Button KindPill(ItemKind kind, string text, Action click)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var plus = new TextBlock { Text = "+", FontSize = 12, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        var glyph = KindIcon(kind, 13);
        glyph.Margin = new Thickness(0, 0, 7, 0);
        content.Children.Add(plus);
        content.Children.Add(glyph);
        content.Children.Add(new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Style = (Style)FindResource("PillButton"), Content = content };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>The Type picker in the item editor: one icon + label per type.</summary>
    private FrameworkElement KindChoice(ItemKind current, Action<ItemKind> set)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var group = Guid.NewGuid().ToString();
        foreach (var (kind, text) in new[] { (ItemKind.Folder, "Folder"), (ItemKind.App, "App"), (ItemKind.Url, "Web link") })
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var glyph = KindIcon(kind, 13);
            glyph.Margin = new Thickness(0, 0, 6, 0);
            content.Children.Add(glyph);
            content.Children.Add(new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            var b = new RadioButton { Style = (Style)FindResource("ToolToggle"), GroupName = group, IsChecked = kind == current, Content = content };
            b.Checked += (_, _) => set(kind);
            panel.Children.Add(b);
        }
        return panel;
    }

    // ------------------------------------------------------------------ save / close

    private void SetStatus(string text, bool error)
    {
        Status.Text = text;
        Status.Foreground = error ? Brushes.Salmon : (Brush)FindResource("RunningBrush");
    }

    private void Save()
    {
        // Make sure a number box being typed in has written its value.
        Keyboard.ClearFocus();
        var problems = SettingsValidator.Validate(_c).ToList();
        if (_badTypos.Count > 0) problems.Add($"Typo fixes: can't read “{_badTypos[0]}”. Write it like  teh -> the.");
        if (problems.Count > 0)
        {
            SetStatus(problems.Count == 1 ? problems[0] : $"{problems[0]}  (+{problems.Count - 1} more)", error: true);
            return;
        }
        try
        {
            if (_autostart != _host.IsAutostartOn()) _host.SetAutostart(_autostart);
            // Keep badge moves and dictionary words WinSpace saved while this window was open.
            var live = _host.Current();
            ConfigCopy.KeepChangesMadeMeanwhile(_c, _opened, live);
            _host.Save(ConfigCopy.Clone(_c));
            _opened = ConfigCopy.Clone(_c);
            SetStatus("Saved. Changes are live.", error: false);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            SetStatus("Couldn't save: " + ex.Message, error: true);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void OpenFile_Click(object sender, RoutedEventArgs e) => _host.OpenFile();
}
