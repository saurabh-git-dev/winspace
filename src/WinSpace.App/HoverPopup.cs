using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// The small card under a misspelled word. It never takes keyboard focus, so the app you are typing
/// in keeps its cursor and selection; you click a fix, "Add to dictionary", or ×.
/// </summary>
internal sealed class HoverPopup : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int MA_NOACTIVATE = 3, WM_MOUSEACTIVATE = 0x21;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    public event Action<string>? Picked;
    public event Action? AddWord;
    public event Action? Dismissed;

    public HoverPopup(WordIssue issue)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Content = BuildContent(issue);
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg != WM_MOUSEACTIVATE) return IntPtr.Zero;
                handled = true;
                return new IntPtr(MA_NOACTIVATE); // clicking a fix must not pull focus from the app
            });
        };
    }

    /// <summary>Shows the card under (or above) the word. Returns where it ended up, in screen pixels.</summary>
    public Native.RECT ShowUnder(Native.RECT word)
    {
        Opacity = 0;
        Show();
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.GetWindowRect(hwnd, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        var work = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(word.Left, word.Bottom)).WorkingArea;
        var x = Math.Clamp(word.Left - 14, work.Left, Math.Max(work.Left, work.Right - w));
        var y = word.Bottom - 6; // the card's outer margin is transparent, so this sits just under the text
        if (y + h > work.Bottom) y = word.Top - h + 6;
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - h));
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        Opacity = 1;
        Native.GetWindowRect(hwnd, out r);
        return r;
    }

    /// <summary>
    /// Acts on mouse press rather than a full click: this window is never activated, and some apps grab the
    /// mouse back before the button's release arrives. The action runs after the event, so closing is safe.
    /// </summary>
    private void OnPress(Button button, Action action)
    {
        var fired = false;
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (fired) return;
            fired = true;
            Dispatcher.BeginInvoke(action);
        };
    }

    /// <summary>For snapshot mode.</summary>
    public static FrameworkElement ContentForSnapshot(WordIssue issue) => new HoverPopup(issue).BuildContent(issue);

    private FrameworkElement BuildContent(WordIssue issue)
    {
        var res = Application.Current.Resources;
        var font = (FontFamily)res["UiFont"];
        var text = (Brush)res["TextBrush"];
        var subtle = (Brush)res["SubtleTextBrush"];
        var flat = (Style)res["FlatButton"];

        var header = new DockPanel { Margin = new Thickness(8, 2, 2, 4) };
        var close = new Button
        {
            Style = flat,
            Content = new TextBlock { Text = "\uE711", FontFamily = (FontFamily)res["IconFont"], FontSize = 10, Foreground = subtle },
            Padding = new Thickness(6, 4, 6, 4),
            ToolTip = "Keep as typed",
        };
        OnPress(close, () => Dismissed?.Invoke());
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock
        {
            Text = issue.Word, FontSize = 13, FontFamily = font, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80)),
            TextDecorations = TextDecorations.Strikethrough,
        });
        title.Children.Add(new TextBlock
        {
            Text = issue.Choices.Count == 0 ? "  not in the dictionary" : "  did you mean",
            FontSize = 12, FontFamily = font, Foreground = subtle, VerticalAlignment = VerticalAlignment.Center,
        });
        header.Children.Add(title);

        var list = new StackPanel();
        list.Children.Add(header);

        var chips = new WrapPanel { Margin = new Thickness(4, 0, 4, 2), MaxWidth = 360 };
        foreach (var (choice, i) in issue.Choices.Take(SmartSpeller.MaxChoices).Select((c, i) => (c, i)))
        {
            var b = new Button
            {
                Style = flat,
                Margin = new Thickness(2),
                Padding = new Thickness(10, 5, 10, 5),
                Background = i == 0 ? (Brush)res["CardBrush"] : Brushes.Transparent,
                Content = new TextBlock
                {
                    Text = choice, FontSize = 14, FontFamily = font, Foreground = text,
                    FontWeight = i == 0 ? FontWeights.SemiBold : FontWeights.Normal,
                },
            };
            OnPress(b, () => Picked?.Invoke(choice));
            chips.Children.Add(b);
        }
        if (chips.Children.Count > 0) list.Children.Add(chips);

        list.Children.Add(new System.Windows.Shapes.Rectangle { Height = 1, Fill = (Brush)res["StrokeBrush"], Margin = new Thickness(6, 4, 6, 2) });
        var add = new Button
        {
            Style = flat,
            Padding = new Thickness(8, 5, 8, 5),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Content = new TextBlock { Text = $"Add “{issue.Word}” to my dictionary", FontSize = 12, FontFamily = font, Foreground = subtle },
        };
        OnPress(add, () => AddWord?.Invoke());
        list.Children.Add(add);

        return new Border
        {
            Margin = new Thickness(10),
            Padding = new Thickness(4),
            MinWidth = 200,
            CornerRadius = new CornerRadius(10),
            Background = (Brush)res["SurfaceBrush"],
            BorderBrush = (Brush)res["StrokeBrush"],
            BorderThickness = new Thickness(1),
            Effect = (System.Windows.Media.Effects.Effect)res["PanelShadow"],
            Child = list,
        };
    }
}
