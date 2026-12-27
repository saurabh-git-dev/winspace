using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WinSpace.Core;

namespace WinSpace;

public partial class QuickBarWindow : Window
{
    private readonly AppController _controller;
    private IReadOnlyList<TileViewModel> _menuSource = Array.Empty<TileViewModel>();
    private ToggleButton? _openMenu;

    /// <summary>
    /// Left out of screen recordings (while you record). Windows is only told while the bar is on screen: changing it on
    /// a hidden bar left its empty background drawn on screen, with nothing in it and nothing to click.
    /// </summary>
    public bool KeepOutOfCaptures
    {
        get => _keepOut;
        set
        {
            _keepOut = value;
            if (IsVisible) SetCaptureAffinity(value);
        }
    }

    private bool _keepOut;

    private void SetCaptureAffinity(bool keepOut)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) Native.SetWindowDisplayAffinity(hwnd, keepOut ? Native.WDA_EXCLUDEFROMCAPTURE : Native.WDA_NONE);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>Hides the bar, first handing Windows back its normal capture setting while the bar is still on screen.</summary>
    public new void Hide()
    {
        if (_keepOut && IsVisible) SetCaptureAffinity(false);
        base.Hide();
    }

    public QuickBarWindow(AppController controller)
    {
        _controller = controller;
        DataContext = controller;
        IsVisibleChanged += (_, e) => { if (e.NewValue is true && _keepOut) SetCaptureAffinity(true); };
        InitializeComponent();
        Backdrop.Attach(this, BackdropKind.Acrylic, () => _look);
        Deactivated += (_, _) =>
        {
            CloseMenu();
            Dismiss();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) CloseMenu();
        };
        PreviewKeyDown += OnKey;
        // The menu is exactly as wide as the bar (at least 420): results never change the window's width.
        BarRow.SizeChanged += (_, _) => MenuPanel.Width = Math.Max(BarRow.ActualWidth - 4, 420);
        // The window is exactly the bar (and menu): Windows draws the frame around it.
        Root.SizeChanged += (_, _) => FitToBar();
    }

    /// <summary>The app to give focus back to when the bar is closed with Esc.</summary>
    public IntPtr ReturnFocusTo { get; set; }

    /// <summary>
    /// Shows the bar centred just above the mouse cursor, on whichever monitor it is on.
    /// When pinned it goes back to its saved spot instead.
    /// </summary>
    public void ShowAtCursor(bool activate = true)
    {
        CloseMenu();
        Opacity = 0;
        if (activate) Show();
        else
        {
            ShowActivated = false;
            Show();
            ShowActivated = true;
        }
        UpdateLayout();
        var hwnd = new WindowInteropHelper(this).Handle;

        Native.GetWindowRect(hwnd, out var rect);
        var w = rect.Right - rect.Left;
        var h = rect.Bottom - rect.Top;
        // Free: near the mouse, or its dragged spot when pinned. Otherwise centred on the display under the mouse.
        var look = _controller.Config.Appearance;
        (int X, int Y)? saved = look.QuickBarSpot == QuickBarSpot.Free && _controller.QuickBarPinned && _controller.Config.Windows.QuickBarAt is { } at
            ? WindowPlacement.Fit(at, w, h)
            : null;
        Native.GetCursorPos(out var cursor);
        var wa = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cursor.X, cursor.Y)).WorkingArea;
        var (x, y) = QuickBarPlacement.Place(look.QuickBarSpot, new PixelRect(wa.X, wa.Y, wa.Width, wa.Height), cursor.X, cursor.Y, w, h, saved);

        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW | (activate ? 0u : Native.SWP_NOACTIVATE));
        Opacity = 1;
        if (!activate) return;
        Native.ForceForeground(hwnd);
        Activate();
        Focus();
    }

    /// <summary>Hides the bar after use — unless it's pinned, then it stays where it is.</summary>
    public void Dismiss()
    {
        if (_controller.QuickBarPinned)
        {
            CloseMenu();
            return;
        }
        Hide();
    }

    /// <summary>Size, see-through, corners and the drag handle, from Settings → Appearance.</summary>
    private AppearanceConfig _look = new();

    public void ApplyAppearance(AppearanceConfig look)
    {
        _look = look;
        AppearanceStyle.Apply(this, Root, look.QuickBarScale, look, BackdropKind.Acrylic);
        Grip.Visibility = look.QuickBarDraggable ? Visibility.Visible : Visibility.Collapsed;
        UpdateLayout();
        FitToBar();
    }

    private void Grip_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        CloseMenu();
        DragMove();
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.GetWindowRect(hwnd, out var r);
        _controller.SaveQuickBarPosition(new ScreenPoint(r.Left, r.Top));
    }

    // ---------------------------------------------------------------- Projects / Folders menus

    private const string MenuName = "Projects & folders";

    private void Projects_Click(object sender, RoutedEventArgs e) => ToggleMenu(ProjectsButton, MenuName, _controller.MenuEntries);

    private void ToggleMenu(ToggleButton button, string title, IReadOnlyList<TileViewModel> source)
    {
        if (_openMenu == button)
        {
            CloseMenu();
            return;
        }
        OpenMenu(button, title, source);
    }

    /// <summary>Opens a menu under the bar listing every project or folder. Typing filters it.</summary>
    internal void OpenMenu(ToggleButton button, string title, IReadOnlyList<TileViewModel> source)
    {
        // Open below the bar if there's room, else above; the bar itself stays put. Height capped to the room.
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.GetWindowRect(hwnd, out var before);
        if (hwnd != IntPtr.Zero && _openMenu is null)
        {
            var work = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
            var look = _controller.Config.Appearance;
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleY * look.QuickBarScale / 100.0; // the bar's own size setting too
            var (above, max) = MenuPlacement.Decide((before.Top - work.Top) / scale, (work.Bottom - before.Bottom) / scale, look.MenuHeight);
            PlaceMenu(above);
            // One fixed height for as long as the menu is open: typing never resizes it.
            MenuListArea.Height = Math.Max(80, max - MenuChrome);
        }

        if (_openMenu is not null) _openMenu.IsChecked = false;
        _openMenu = button;
        button.IsChecked = true;
        _menuSource = source;
        MenuTitle.Text = title;
        MenuSearch.Text = "";
        Filter();
        MenuPanel.Visibility = Visibility.Visible;
        UpdateLayout();
        MenuSearch.Focus();

        if (hwnd == IntPtr.Zero || !IsVisible || _menuAbove) return;
        // Last resort (tiny screens): if the menu still runs off the bottom, lift the window.
        Native.GetWindowRect(hwnd, out var after);
        var area = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
        var overflow = after.Bottom - area.Bottom;
        if (overflow > 0)
        {
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, before.Left, Math.Max(area.Top, before.Top - overflow), 0, 0, Native.SWP_NOSIZE);
        }
    }

    /// <summary>Search box, footer and margins around the list, in DIPs.</summary>
    private const double MenuChrome = 96;

    private bool _menuAbove;

    /// <summary>Puts the menu above or below the bar row. While it's above, the window grows upward (see OnSizeChanged).</summary>
    private void PlaceMenu(bool above)
    {
        _menuAbove = above;
        if (MenuPanel.Parent is not Panel stack) return;
        stack.Children.Remove(MenuPanel);
        stack.Children.Insert(above ? 0 : stack.Children.Count, MenuPanel);
        MenuPanel.Margin = above ? new Thickness(2, 2, 2, 6) : new Thickness(2, 6, 2, 2);

        // Search box next to the bar: first when the menu is below, last when it's above.
        FrameworkElement[] order = above
            ? new FrameworkElement[] { MenuFooter, MenuListArea, MenuSearchBox }
            : new FrameworkElement[] { MenuSearchBox, MenuListArea, MenuFooter };
        MenuStack.Children.Clear();
        foreach (var e in order) MenuStack.Children.Add(e);
        MenuListArea.Margin = above ? new Thickness(0, 0, 0, 2) : new Thickness(0, 2, 0, 0);
        MenuFooter.Margin = above ? new Thickness(8, 0, 0, 4) : new Thickness(8, 4, 0, 0);
    }

    private void FitToBar()
    {
        var scale = Root.LayoutTransform is ScaleTransform s ? s.ScaleX : 1;
        Width = Math.Ceiling(Root.ActualWidth * scale);
        Height = Math.Ceiling(Root.ActualHeight * scale);
    }

    /// <summary>With the menu above the bar, keep the window's bottom edge fixed so the bar never moves.</summary>
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (_menuAbove && info.HeightChanged && info.PreviousSize.Height > 0)
            Top -= info.NewSize.Height - info.PreviousSize.Height;
    }

    private void CloseMenu()
    {
        if (_openMenu is null) return;
        _openMenu.IsChecked = false;
        _openMenu = null;
        MenuPanel.Visibility = Visibility.Collapsed;
        MenuSearch.Text = "";
        if (_menuAbove)
        {
            UpdateLayout(); // shrink while still bottom-anchored, then go back to the normal layout
            PlaceMenu(false);
        }
    }

    /// <summary>For the typing self-test: time spent in each search update (ranking and building rows).</summary>
    internal static readonly List<double> FilterTimes = new();

    private void Filter()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            FilterNow();
        }
        finally
        {
            if (FilterTimes.Count < 1000) FilterTimes.Add(sw.Elapsed.TotalMilliseconds);
        }
    }

    private void FilterNow()
    {
        var query = MenuSearch.Text;
        MenuHint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (query.Trim().Length == 0 || _controller.Search is null)
        {
            // Nothing typed: your saved projects and folders, under their own headings.
            var shown = QuickMenu.Filter(_menuSource, t => t.Name, t => $"{t.Path} {t.Group}", query);
            ShowRows(shown.OrderBy(t => t.Section == "Projects" ? 0 : 1).ToList(), pending: false);
            MenuCount.Text = $"{_menuSource.Count}";
            return;
        }

        // Typed: search the whole PC. Instant results now; files from the index join a moment later.
        _controller.Search.Search(query, (rows, pending) =>
        {
            if (MenuSearch.Text != query) return; // you've typed on since
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var tiles = rows.Select(r => _controller.TileForResult(r.Result.Item, r.Section)).ToList();
            ShowRows(tiles, pending);
            MenuCount.Text = pending ? "searching…" : SearchLayout.CountText(tiles.Count, _controller.Search.Found);
            _controller.LoadIconsLater(tiles);
            if (FilterTimes.Count < 1000) FilterTimes.Add(sw.Elapsed.TotalMilliseconds);
        });
    }

    /// <summary>Shows rows grouped by their section, in the order given. Keeps your selection if it's still there.</summary>
    private void ShowRows(IReadOnlyList<TileViewModel> rows, bool pending)
    {
        var selectedKey = (MenuList.SelectedItem as TileViewModel)?.Search?.Key;
        var keepSelection = selectedKey is not null && MenuList.SelectedIndex > 0; // you moved it yourself
        var view = new System.Windows.Data.ListCollectionView(rows.ToList());
        view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(TileViewModel.Section)));
        MenuList.ItemsSource = view;
        var index = keepSelection ? rows.ToList().FindIndex(t => t.Search?.Key == selectedKey) : -1;
        MenuList.SelectedIndex = index >= 0 ? index : rows.Count > 0 ? 0 : -1;
        MenuEmpty.Text = pending ? "Searching…" : "Nothing matches";
        MenuEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool _filterQueued;

    /// <summary>
    /// Searches once the keys already pressed are in: a fast burst of typing runs one search for the last text,
    /// not one per key, and the letters always show first.
    /// </summary>
    private void MenuSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_filterQueued) return;
        _filterQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            if (!_filterQueued) return; // a key (Enter, arrows) ran it already
            _filterQueued = false;
            Filter();
        });
    }

    private void MenuSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (_filterQueued && e.Key is Key.Enter or Key.Up or Key.Down or Key.Tab)
        {
            _filterQueued = false; // the queued search then sees nothing to do
            Filter();
        }
        var count = MenuList.Items.Count;
        switch (e.Key)
        {
            case Key.Down when count > 0:
                MenuList.SelectedIndex = (MenuList.SelectedIndex + 1) % count;
                break;
            case Key.Up when count > 0:
                MenuList.SelectedIndex = (MenuList.SelectedIndex - 1 + count) % count;
                break;
            case Key.Enter:
                if (MenuList.SelectedItem is TileViewModel tile) _controller.RunFromMenu(tile, MenuSearch.Text);
                break;
            case Key.Escape:
                CloseMenu();
                Focus();
                break;
            default:
                return;
        }
        if (MenuList.SelectedItem is not null) MenuList.ScrollIntoView(MenuList.SelectedItem);
        e.Handled = true;
    }

    /// <summary>The star on a row: save the folder, make it a code project, or remove it. Keeps the menu open.</summary>
    private void Star_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TileViewModel tile }) tile.ToggleFavorite?.Invoke();
        MenuSearch.Focus();
        e.Handled = true;
    }

    private static bool InsideButton(DependencyObject? d)
    {
        for (; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase) return true;
        return false;
    }

    private void MenuList_Click(object sender, MouseButtonEventArgs e)
    {
        if (InsideButton(e.OriginalSource as DependencyObject)) return; // the star handles itself
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(MenuList, source) is ListBoxItem { DataContext: TileViewModel tile })
        {
            _controller.RunFromMenu(tile, MenuSearch.Text);
        }
    }

    // ---------------------------------------------------------------- keys on the bar itself

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_openMenu is not null) return; // the search box handles keys while a menu is open

        if (e.Key == Key.Escape)
        {
            Dismiss(); // a pinned bar stays; Esc just hands focus back
            Native.RestoreForeground(ReturnFocusTo); // back to the app you were typing in
            e.Handled = true;
            return;
        }

        // Just start typing: any letter opens the search with that letter in it.
        if (e.Key is >= Key.A and <= Key.Z && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            var ch = (char)('a' + (e.Key - Key.A));
            if (Keyboard.Modifiers == ModifierKeys.Shift) ch = char.ToUpperInvariant(ch);
            OpenMenu(ProjectsButton, MenuName, _controller.MenuEntries);
            MenuSearch.Text = ch.ToString();
            MenuSearch.CaretIndex = MenuSearch.Text.Length;
            e.Handled = true;
            return;
        }

        // 1-9 run the n-th tile, left to right.
        var n = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        if (n < 0) return;
        var tile = _controller.QuickItems.Concat(_controller.QuickTools).ElementAtOrDefault(n);
        if (tile is null) return;
        e.Handled = true;
        _controller.Run(tile);
    }

    /// <summary>For snapshot mode: type into the open menu's search box.</summary>
    internal void PlaceMenuForSnapshot(bool above) => PlaceMenu(above);

    internal void TypeInMenu(string text)
    {
        MenuSearch.Text = text;
        MenuSearch.CaretIndex = text.Length;
    }

    private void Expand_Click(object sender, RoutedEventArgs e) => _controller.ShowPanelInFront();
}
