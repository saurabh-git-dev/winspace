using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// The round counter on the text box you are typing in. It never takes keyboard focus.
/// Click opens the review card; drag moves it (the spot is remembered per app).
/// </summary>
internal sealed class FieldBadge : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int MA_NOACTIVATE = 3, WM_MOUSEACTIVATE = 0x21;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    private static readonly Color Green = Color.FromRgb(0x4A, 0xDE, 0x80);
    private static readonly Color Amber = Color.FromRgb(0xF5, 0x9E, 0x0B);
    private static readonly Color Blue = Color.FromRgb(0x3B, 0x82, 0xF6);
    private static readonly Color Grey = Color.FromRgb(0x6B, 0x72, 0x80);

    private readonly Ellipse _circle = new() { Width = 24, Height = 24, StrokeThickness = 1.5 };
    private readonly TextBlock _label = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private Native.POINT _pressAt;
    private Native.RECT _windowAtPress;
    private readonly BadgeDrag _drag = new();

    /// <summary>Clicked without dragging.</summary>
    public event Action? Clicked;

    /// <summary>Dropped after a drag; the badge centre in screen pixels.</summary>
    public event Action<int, int>? Dropped;

    public bool IsDragging => _drag.IsDragging;

    public FieldBadge()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Cursor = Cursors.Hand;
        Content = BuildContent();
        SetTone(BadgeTone.Checking, 0);

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg != WM_MOUSEACTIVATE) return IntPtr.Zero;
                handled = true;
                return new IntPtr(MA_NOACTIVATE); // clicking must not pull focus from the text box
            });
        };

        MouseLeftButtonDown += (_, e) =>
        {
            Native.GetCursorPos(out _pressAt);
            Native.GetWindowRect(Handle, out _windowAtPress);
            _drag.Press();
            CaptureMouse();
            e.Handled = true;
        };
        MouseMove += (_, _) =>
        {
            Native.GetCursorPos(out var now);
            int dx = now.X - _pressAt.X, dy = now.Y - _pressAt.Y;
            if (!_drag.Move(dx, dy)) return;
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, _windowAtPress.Left + dx, _windowAtPress.Top + dy, 0, 0,
                Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        };
        MouseLeftButtonUp += (_, e) =>
        {
            // Decide first: releasing the capture below fires LostMouseCapture, which used to reset the
            // drag before it was read, so every drop was treated as a click and never saved.
            var result = _drag.Release();
            ReleaseMouseCapture();
            e.Handled = true;
            if (result == BadgeRelease.Drop)
            {
                Native.GetWindowRect(Handle, out var r);
                Dropped?.Invoke((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            }
            else if (result == BadgeRelease.Click)
            {
                Clicked?.Invoke();
            }
        };
        LostMouseCapture += (_, _) => _drag.Cancel();
    }

    private IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    private FrameworkElement BuildContent()
    {
        _label.FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        var grid = new Grid { Margin = new Thickness(4) };
        grid.Children.Add(_circle);
        grid.Children.Add(_label);
        grid.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.45 };
        return grid;
    }

    public void SetTone(BadgeTone tone, int count)
    {
        var (fill, stroke, text, glyph) = tone switch
        {
            BadgeTone.Clean => (Color.FromRgb(0x1F, 0x29, 0x37), Green, Green, true),
            BadgeTone.Spelling => (Amber, Color.FromRgb(0xFD, 0xE6, 0x8A), Colors.White, false),
            BadgeTone.Grammar => (Blue, Color.FromRgb(0xBF, 0xDB, 0xFE), Colors.White, false),
            BadgeTone.TooLong => (Color.FromRgb(0x1F, 0x29, 0x37), Grey, Grey, false),
            _ => (Color.FromRgb(0x1F, 0x29, 0x37), Grey, Grey, false),
        };
        _circle.Fill = new SolidColorBrush(fill);
        _circle.Stroke = new SolidColorBrush(stroke);
        _label.Foreground = new SolidColorBrush(text);
        _label.FontWeight = FontWeights.SemiBold;
        if (glyph)
        {
            _label.FontFamily = (FontFamily)Application.Current.Resources["IconFont"];
            _label.FontSize = 11;
            _label.Text = "\uE73E"; // check mark
        }
        else
        {
            _label.FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
            _label.FontSize = count > 9 ? 10 : 12;
            _label.Text = tone switch
            {
                BadgeTone.Checking => "…",
                BadgeTone.TooLong => "!",
                _ => count > 99 ? "99+" : count.ToString(),
            };
        }
        ToolTip = tone switch
        {
            BadgeTone.Clean => "No mistakes found",
            BadgeTone.TooLong => "Too much text here: select some and press the fix key",
            BadgeTone.Checking => "Checking…",
            _ => $"{count} to review · click to fix · drag to move",
        };
    }

    /// <summary>Centres the badge on a screen point (pixels) and shows it.</summary>
    public void MoveCenterTo(int x, int y)
    {
        if (IsDragging) return;
        if (!IsVisible) Show();
        var hwnd = Handle;
        Native.GetWindowRect(hwnd, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        if (r.Left == x - w / 2 && r.Top == y - h / 2) return;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x - w / 2, y - h / 2, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    /// <summary>For snapshot mode: a row of badges in every state.</summary>
    public static FrameworkElement SnapshotRow()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
        foreach (var (tone, n) in new[] { (BadgeTone.Clean, 0), (BadgeTone.Spelling, 3), (BadgeTone.Grammar, 2), (BadgeTone.Checking, 0), (BadgeTone.TooLong, 0) })
        {
            var b = new FieldBadge();
            b.SetTone(tone, n);
            var content = (FrameworkElement)b.Content;
            b.Content = null;
            row.Children.Add(content);
        }
        return row;
    }
}
