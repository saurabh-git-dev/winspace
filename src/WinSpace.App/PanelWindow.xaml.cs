using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// The expanded view. It lives on the desktop behind other windows, and comes to the front
/// on the hotkey, the quick bar's expand button, the tray icon or its taskbar button.
/// </summary>
public partial class PanelWindow : Window
{
    private readonly AppController _controller;
    private bool _placed;
    private bool _inFront;

    public PanelWindow(AppController controller)
    {
        _controller = controller;
        DataContext = controller;
        InitializeComponent();
        Backdrop.Attach(this, BackdropKind.Mica, () => _look);
        Deactivated += (_, _) =>
        {
            if (_controller.PanelPinned) _inFront = false; // stays on top, but you've moved on to another window
            else SendToDesktop();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (_controller.PanelPinned) Native.RestoreForeground(ReturnFocusTo); // pinned: keep it, hand focus back
                else SendToDesktop();
                e.Handled = true;
            }
        };
    }

    /// <summary>
    /// Whether the panel is showing in front. Tracked by hand: after being sent back the window
    /// can stay "active" in Windows' eyes while sitting behind everything.
    /// </summary>
    public bool IsInFront => IsVisible && _inFront;

    /// <summary>Pinned: show it above other windows without taking focus, and keep it there.</summary>
    public void PinOnTop()
    {
        if (!IsVisible)
        {
            ShowActivated = false;
            EnsureShown();
            ShowActivated = true;
        }
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    /// <summary>The app to give focus back to when the panel is sent away with Esc or the ↓ button.</summary>
    public IntPtr ReturnFocusTo { get; set; }

    public void SetTexts(string hint, string footer)
    {
        TitleBox.ToolTip = hint + "\n" + footer;
    }

    private UsageMeters? _usage;

    /// <summary>Shows a reading in the footer (built on first use).</summary>
    public void ShowUsage(UsageSample sample)
    {
        _usage ??= new UsageMeters(UsageRow);
        _usage.Show(sample);
    }

    public void ShowOnDesktop()
    {
        EnsureShown();
        SendToDesktop();
    }

    public void BringToFront()
    {
        EnsureShown();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
        Native.ForceForeground(hwnd);
        Activate();
        _inFront = true;
    }

    /// <summary>
    /// Drops the panel behind every other window so it acts like a desktop widget.
    /// A pinned panel stays on top and only gives focus back.
    /// </summary>
    public void SendToDesktop()
    {
        _inFront = false;
        if (!IsVisible) return;
        if (_controller.PanelPinned)
        {
            if (IsActive) Native.RestoreForeground(ReturnFocusTo);
            return;
        }
        var wasActive = IsActive;
        if (!_controller.Config.ShowPanelOnDesktop)
        {
            // Not kept on the desktop: out of the way means hidden, until the quick bar keys bring it back.
            Hide();
            if (wasActive) Native.RestoreForeground(ReturnFocusTo);
            return;
        }
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-2) /* HWND_NOTOPMOST */, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        Native.SetWindowPos(hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        if (wasActive) Native.RestoreForeground(ReturnFocusTo); // don't leave focus on a window you can't see
    }

    /// <summary>Width, size, see-through and corners, from Settings → Appearance. The right edge stays put when the width changes.</summary>
    private AppearanceConfig _look = new();

    public void ApplyAppearance(AppearanceConfig look)
    {
        _look = look;
        AppearanceStyle.Apply(this, Root, look.PanelScale, look, BackdropKind.Mica);
        if (Math.Abs(Width - look.PanelWidth) < 0.5) return;
        if (_placed) Left += Width - look.PanelWidth;
        Width = look.PanelWidth;
    }

    private void EnsureShown()
    {
        if (!_placed)
        {
            var work = SystemParameters.WorkArea;
            Left = work.Right - Width - 4;
            Top = work.Top + 4;
            _placed = true;
            if (_controller.Config.Windows.PanelAt is { } saved)
            {
                // Saved in screen pixels: place after the window exists so the monitor's scaling is known.
                if (!IsVisible) Show();
                var hwnd = new WindowInteropHelper(this).Handle;
                Native.GetWindowRect(hwnd, out var r);
                var (x, y) = WindowPlacement.Fit(saved, r.Right - r.Left, r.Bottom - r.Top);
                Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            }
        }
        if (!IsVisible) Show();
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        DragMove();
        Native.GetWindowRect(new WindowInteropHelper(this).Handle, out var r);
        _controller.SavePanelPosition(new WinSpace.Core.ScreenPoint(r.Left, r.Top));
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => _controller.LockPc();
    private void Reload_Click(object sender, RoutedEventArgs e) => _controller.Reload();
    private void Screenshot_Click(object sender, RoutedEventArgs e) => _controller.StartCapture();
    private void Settings_Click(object sender, RoutedEventArgs e) => _controller.OpenSettings();
    private void Back_Click(object sender, RoutedEventArgs e)
    {
        _controller.PanelPinned = false; // ↓ means "out of the way": unpin and drop to the desktop
        SendToDesktop();
    }
    private void ShotFolder_Click(object sender, RoutedEventArgs e) => _controller.OpenScreenshotFolder();
    private void Record_Click(object sender, RoutedEventArgs e) => _controller.ToggleRecording();
    private void RecordingsFolder_Click(object sender, RoutedEventArgs e) => _controller.OpenRecordingFolder();
    private static MediaViewModel? MediaOf(object sender) => (sender as FrameworkElement)?.DataContext as MediaViewModel;
    private void MediaOpen_Click(object sender, RoutedEventArgs e) { if (MediaOf(sender) is { } m) _controller.OpenMedia(m); }
    private void MediaCopy_Click(object sender, RoutedEventArgs e) { if (MediaOf(sender) is { } m) _controller.CopyMedia(m); }
    private void MediaFolder_Click(object sender, RoutedEventArgs e) { if (MediaOf(sender) is { } m) _controller.ShowMediaInFolder(m); }
    private void MediaClose_Click(object sender, RoutedEventArgs e) { if (MediaOf(sender) is { } m) _controller.CloseMedia(m); }

    // ---------------------------------------------------------------- right-click on a tile

    /// <summary>Right-click a saved tile: Remove, and for folders Mark as code / Unmark code.</summary>
    private void Tiles_RightClick(object sender, MouseButtonEventArgs e)
    {
        var tile = (e.OriginalSource as FrameworkElement)?.DataContext as TileViewModel
                   ?? ((e.OriginalSource as FrameworkContentElement)?.DataContext as TileViewModel);
        if (tile?.Saved is not { } saved) return;
        e.Handled = true;

        var menu = new ContextMenu { Style = (Style)FindResource("WsContextMenu"), PlacementTarget = this };
        if (saved.Kind == WinSpace.Core.ItemKind.Folder)
        {
            var repo = CodeIcon.IsRepo(saved.Path);
            var code = new MenuItem
            {
                Style = (Style)FindResource("WsMenuItem"),
                Header = repo ? "Opens as code (git repository)" : saved.Code ? "Unmark code" : "Mark as code",
                Icon = MenuGlyph(repo || !saved.Code ? "\uE943" : "\uE8B7"),
                IsEnabled = !repo,
            };
            code.Click += (_, _) => _controller.SetCode(tile, !saved.Code);
            menu.Items.Add(code);
            menu.Items.Add(new Separator { Style = (Style)FindResource("WsMenuSeparator") });
        }
        var remove = new MenuItem { Style = (Style)FindResource("WsMenuItem"), Header = "Remove", Icon = MenuGlyph("\uE74D") };
        remove.Click += (_, _) => _controller.RemoveSaved(tile);
        menu.Items.Add(remove);
        menu.IsOpen = true;
    }

    private TextBlock MenuGlyph(string glyph) => new()
    {
        Text = glyph, Style = (Style)FindResource("IconText"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
    };
}
