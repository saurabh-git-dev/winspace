using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WinSpace.Core;
using Forms = System.Windows.Forms;

namespace WinSpace;

/// <summary>
/// Picks an app window to record: a see-through layer over the display under the mouse that outlines the window
/// beneath it, with its title. Click picks it; Esc or right-click cancels.
/// </summary>
internal sealed class WindowPicker : Window
{
    private static readonly Brush RecordRed = new SolidColorBrush(Color.FromRgb(0xF0, 0x4E, 0x4E));

    private readonly Action<AppWindow> _picked;
    private readonly List<AppWindow> _windows = WindowList.FrontToBack();
    private readonly Border _highlight = new()
    {
        BorderBrush = RecordRed,
        BorderThickness = new Thickness(3),
        Background = new SolidColorBrush(Color.FromArgb(0x22, 0xF0, 0x4E, 0x4E)),
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };
    private readonly TextBlock _titleText = new() { Foreground = Brushes.White, FontSize = 13, MaxWidth = 520, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _titleTag;
    private readonly Canvas _canvas = new();
    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private PixelRect _screen;
    private AppWindow? _hover;
    private bool _done;

    public WindowPicker(Action<AppWindow> picked)
    {
        _picked = picked;
        Title = "WinSpace recording";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.Hand;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // catches the mouse everywhere
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");

        _titleTag = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1C, 0x1C, 0x20)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 4, 10, 4),
            Child = _titleText,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        var hint = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 40),
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1C, 0x1C, 0x20)),
            BorderBrush = (Brush)Application.Current.FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 8, 14, 8),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)),
                FontSize = 13,
                Text = "Click a window to record just that window  ·  Esc to cancel",
            },
        };
        _canvas.Children.Add(_highlight);
        _canvas.Children.Add(_titleTag);
        Content = new Grid { Children = { _canvas, hint } };

        SourceInitialized += (_, _) =>
        {
            Native.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, Native.WDA_EXCLUDEFROMCAPTURE);
            Follow(force: true);
        };
        Loaded += (_, _) =>
        {
            Activate();
            Native.ForceForeground(new WindowInteropHelper(this).Handle);
            Focus();
        };
        MouseLeftButtonUp += (_, _) => { if (_hover is { } w) Pick(w); };
        MouseRightButtonUp += (_, _) => Cancel();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Cancel(); };
        Deactivated += (_, _) => Cancel();
        _follow.Tick += (_, _) => Follow(force: false);
        _follow.Start();
        Closed += (_, _) => _follow.Stop();
    }

    /// <summary>Keeps the layer on the mouse's display and outlines the window under the mouse.</summary>
    private void Follow(bool force)
    {
        Native.GetCursorPos(out var cursor);
        var bounds = Forms.Screen.FromPoint(new System.Drawing.Point(cursor.X, cursor.Y)).Bounds;
        var screen = new PixelRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        var hwnd = new WindowInteropHelper(this).Handle;
        if ((force || screen != _screen) && hwnd != IntPtr.Zero)
        {
            _screen = screen;
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, screen.X, screen.Y, screen.Width, screen.Height, Native.SWP_SHOWWINDOW);
        }

        var index = RecordingMath.WindowAt(_windows.Select(w => w.Bounds).ToList(), cursor.X, cursor.Y);
        var hover = index >= 0 ? _windows[index] : null;
        if (hover == _hover && !force) return;
        _hover = hover;
        Draw();
    }

    private void Draw()
    {
        if (_hover is not { } w || ActualWidth <= 0)
        {
            _highlight.Visibility = _titleTag.Visibility = Visibility.Collapsed;
            return;
        }
        var s = _screen.Width / ActualWidth; // physical pixels per WPF unit
        var r = new Rect((w.Bounds.X - _screen.X) / s, (w.Bounds.Y - _screen.Y) / s, w.Bounds.Width / s, w.Bounds.Height / s);
        r.Intersect(new Rect(0, 0, ActualWidth, ActualHeight));
        if (r.IsEmpty)
        {
            _highlight.Visibility = _titleTag.Visibility = Visibility.Collapsed;
            return;
        }
        Canvas.SetLeft(_highlight, r.X);
        Canvas.SetTop(_highlight, r.Y);
        _highlight.Width = r.Width;
        _highlight.Height = r.Height;
        _titleText.Text = $"{w.Title}   {w.Bounds.Width} × {w.Bounds.Height}";
        _titleTag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_titleTag, r.X + 12);
        Canvas.SetTop(_titleTag, r.Y + 12);
        _highlight.Visibility = _titleTag.Visibility = Visibility.Visible;
    }

    private void Pick(AppWindow window)
    {
        if (_done) return;
        _done = true;
        Close();
        _picked(window);
    }

    private void Cancel()
    {
        if (_done) return;
        _done = true;
        Close();
    }
}
