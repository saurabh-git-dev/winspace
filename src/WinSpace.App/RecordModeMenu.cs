using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WinSpace.Core;

namespace WinSpace;

/// <summary>One choice in the record menu.</summary>
internal sealed record RecordChoice(string Glyph, string Label, string Detail, Key Key, Action Pick);

/// <summary>
/// The record button's menu, shown at the mouse: Area, Last area, Window, Full screen, All screens.
/// Click one or press its letter; Esc or clicking elsewhere closes it.
/// </summary>
internal sealed class RecordModeMenu : Window
{
    private readonly IReadOnlyList<RecordChoice> _choices;
    private bool _done;

    public RecordModeMenu(IReadOnlyList<RecordChoice> choices)
    {
        _choices = choices;
        Title = "WinSpace recording";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");

        var list = new StackPanel();
        list.Children.Add(new TextBlock
        {
            Text = "Record",
            FontSize = 11,
            Foreground = (Brush)Application.Current.FindResource("SubtleTextBrush"),
            Margin = new Thickness(10, 2, 0, 6),
        });
        foreach (var choice in choices) list.Children.Add(Row(choice));

        Content = new Border
        {
            Margin = new Thickness(10),
            Width = 270,
            Background = new SolidColorBrush(Color.FromArgb(0xF7, 0x1C, 0x1C, 0x20)),
            BorderBrush = (Brush)Application.Current.FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(6, 8, 6, 6),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.5 },
            Child = list,
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowDisplayAffinity(hwnd, Native.WDA_EXCLUDEFROMCAPTURE);
        };
        Loaded += (_, _) =>
        {
            PlaceAtCursor();
            Activate();
            Native.ForceForeground(new WindowInteropHelper(this).Handle);
            Focus();
        };
        KeyDown += OnKey;
        Deactivated += (_, _) => Cancel();
    }

    private Button Row(RecordChoice choice)
    {
        var key = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 1, 6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = choice.Key.ToString(), FontSize = 11, Foreground = (Brush)Application.Current.FindResource("SubtleTextBrush") },
        };
        DockPanel.SetDock(key, Dock.Right);
        var icon = new TextBlock
        {
            Text = choice.Glyph,
            FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
            FontSize = 16,
            Width = 22,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.FindResource("AccentBrush"),
        };
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = choice.Label, FontSize = 13 },
                new TextBlock { Text = choice.Detail, FontSize = 11, Foreground = (Brush)Application.Current.FindResource("SubtleTextBrush"), TextTrimming = TextTrimming.CharacterEllipsis },
            },
        };
        var button = new Button
        {
            Style = (Style)Application.Current.FindResource("FlatButton"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 1, 0, 1),
            Focusable = false,
            Content = new DockPanel { LastChildFill = true, Children = { key, icon, text } },
        };
        button.Click += (_, _) => Pick(choice);
        return button;
    }

    /// <summary>Opens just below and right of the mouse, kept on its display.</summary>
    private void PlaceAtCursor()
    {
        Native.GetCursorPos(out var p);
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(p.X, p.Y)).WorkingArea;
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.GetWindowRect(hwnd, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        var x = Math.Clamp(p.X - 20, screen.Left, Math.Max(screen.Left, screen.Right - w));
        var y = p.Y + h <= screen.Bottom ? p.Y : Math.Max(screen.Top, p.Y - h);
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Cancel();
            return;
        }
        foreach (var choice in _choices)
        {
            if (choice.Key != e.Key) continue;
            e.Handled = true;
            Pick(choice);
            return;
        }
    }

    private void Pick(RecordChoice choice)
    {
        if (_done) return;
        _done = true;
        Close();
        choice.Pick();
    }

    private void Cancel()
    {
        if (_done) return;
        _done = true;
        Close();
    }
}
