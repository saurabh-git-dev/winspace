using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace WinSpace;

/// <summary>
/// "Turn on the microphone?" before recording sound. Kept out of the recording itself, like the controls,
/// and placed next to them.
/// </summary>
internal sealed class SoundConfirm : Window
{
    private readonly TaskCompletionSource<bool> _answer = new();
    private readonly Rect _near;

    /// <param name="near">The recording controls' bounds in pixels; the box sits just below or above them.</param>
    public static Task<bool> AskAsync(bool mic, Rect near)
    {
        var box = new SoundConfirm(mic, near) { Opacity = 0 };
        box.Show();
        return box._answer.Task;
    }

    private SoundConfirm(bool mic, Rect near)
    {
        _near = near;
        var res = Application.Current.Resources;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = (FontFamily)res["UiFont"];
        Title = "WinSpace recording";

        var title = mic ? "Turn on the microphone?" : "Record the PC's sound?";
        var detail = mic
            ? "Your voice and anything near the mic will be in this recording from now on."
            : "Everything the speakers play (calls, videos, notifications) will be in this recording from now on.";

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(Button("Cancel", accent: false, () => Answer(false)));
        buttons.Children.Add(Button(mic ? "Turn on mic" : "Turn on sound", accent: true, () => Answer(true)));

        var body = new StackPanel { Width = 300 };
        body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new TextBlock { Text = mic ? "\uE720" : "\uE767", FontFamily = (FontFamily)res["IconFont"], FontSize = 16, Foreground = (Brush)res["AccentBrush"], VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) },
                new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = (Brush)res["TextBrush"], VerticalAlignment = VerticalAlignment.Center },
            },
        });
        body.Children.Add(new TextBlock { Text = detail, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)res["SubtleTextBrush"], Margin = new Thickness(26, 6, 0, 0) });
        body.Children.Add(buttons);

        Content = new Border
        {
            Margin = new Thickness(12),
            Padding = new Thickness(16, 14, 16, 14),
            CornerRadius = new CornerRadius(10),
            Background = (Brush)res["SurfaceBrush"],
            BorderBrush = (Brush)res["StrokeBrush"],
            BorderThickness = new Thickness(1),
            Effect = (System.Windows.Media.Effects.Effect)res["PanelShadow"],
            Child = body,
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Answer(true);
            else if (e.Key == Key.Escape) Answer(false);
            else return;
            e.Handled = true;
        };
        Deactivated += (_, _) => Answer(false);
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(hwnd, Native.WS_EX_TOOLWINDOW);
            Native.SetWindowDisplayAffinity(hwnd, Native.WDA_EXCLUDEFROMCAPTURE); // never in the recording
        };
        Loaded += (_, _) => Place();
    }

    private Button Button(string text, bool accent, Action click)
    {
        var res = Application.Current.Resources;
        var b = new Button
        {
            Style = (Style)res["FlatButton"],
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(14, 6, 14, 6),
            Background = accent ? (Brush)res["AccentBrush"] : (Brush)res["CardBrush"],
            Content = new TextBlock { Text = text, FontSize = 12, Foreground = accent ? (Brush)res["OnAccentBrush"] : (Brush)res["TextBrush"] },
        };
        b.Click += (_, _) => click();
        return b;
    }

    private void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.GetWindowRect(hwnd, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        var work = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)(_near.X + _near.Width / 2), (int)(_near.Y + _near.Height / 2))).WorkingArea;
        var x = (int)(_near.X + _near.Width / 2 - w / 2.0);
        var y = (int)_near.Bottom;
        if (y + h > work.Bottom) y = (int)_near.Top - h;
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - w));
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - h));
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
        Opacity = 1;
        Native.ForceForeground(hwnd);
        Activate();
    }

    private void Answer(bool yes)
    {
        if (!_answer.TrySetResult(yes)) return;
        Close();
    }
}
