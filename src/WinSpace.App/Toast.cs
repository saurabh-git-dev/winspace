using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WinSpace;

/// <summary>A small note that appears near the text for two seconds. It never takes focus or clicks.</summary>
internal static class Toast
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    private static Window? _current;

    /// <param name="anchor">Screen pixels to show it under; null for bottom centre of the screen.</param>
    public static void Show(string text, Native.POINT? anchor, bool good = true)
    {
        _current?.Close();

        var label = new TextBlock
        {
            Text = text,
            FontSize = 13,
            Foreground = (Brush)Application.Current.Resources["TextBrush"],
            FontFamily = (FontFamily)Application.Current.Resources["UiFont"],
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 460,
        };
        var mark = new TextBlock
        {
            Text = good ? "\uE73E" : "\uE946",
            FontFamily = (FontFamily)Application.Current.Resources["IconFont"],
            FontSize = 14,
            Margin = new Thickness(0, 1, 8, 0),
            Foreground = good ? (Brush)Application.Current.Resources["RunningBrush"] : (Brush)Application.Current.Resources["SubtleTextBrush"],
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(mark);
        row.Children.Add(label);

        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            Opacity = 0,
            Content = new Border
            {
                Margin = new Thickness(10),
                Padding = new Thickness(12, 8, 14, 8),
                CornerRadius = new CornerRadius(10),
                Background = (Brush)Application.Current.Resources["SurfaceBrush"],
                BorderBrush = (Brush)Application.Current.Resources["StrokeBrush"],
                BorderThickness = new Thickness(1),
                Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["PanelShadow"],
                Child = row,
            },
        };

        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT);
        };
        window.Loaded += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            Native.GetWindowRect(hwnd, out var r);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            Native.GetCursorPos(out var cursor);
            var at = anchor ?? cursor;
            var work = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(at.X, at.Y)).WorkingArea;
            int x, y;
            if (anchor is { } a)
            {
                x = a.X - 16;
                y = a.Y + 6;
                if (y + h > work.Bottom) y = a.Y - h - 28;
            }
            else
            {
                x = work.Left + (work.Width - w) / 2;
                y = work.Bottom - h - 24;
            }
            x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - w));
            y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - h));
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200 + Math.Min(2000, text.Length * 20)) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            fade.Completed += (_, _) => window.Close();
            window.BeginAnimation(UIElement.OpacityProperty, fade);
        };
        window.Closed += (_, _) =>
        {
            timer.Stop();
            if (_current == window) _current = null;
        };

        _current = window;
        window.Show();
        timer.Start();
    }
}
