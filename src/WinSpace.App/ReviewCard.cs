using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// Shows the selected text with every fix marked: green = sure spelling fix, amber = check this word,
/// blue = grammar. Click a mark (or Tab to it) to pick another option or keep your text; Enter applies all.
/// </summary>
internal sealed class ReviewCard : Window
{
    private static readonly Color Green = Color.FromRgb(0x4A, 0xDE, 0x80);
    private static readonly Color Amber = Color.FromRgb(0xFB, 0xBF, 0x24);
    private static readonly Color Blue = Color.FromRgb(0x60, 0xA5, 0xFA);
    private static readonly Color Grey = Color.FromRgb(0x9C, 0xA3, 0xAF);

    private readonly ReviewModel _model;
    private readonly Action<string>? _addToDictionary;
    private readonly TaskCompletionSource<string?> _result = new();
    private readonly Native.POINT _anchor;
    private readonly TextBlock _text = new();
    private readonly StackPanel _detail = new();
    private int _active;

    private ReviewCard(ReviewModel model, Native.POINT anchor, Action<string>? addToDictionary)
    {
        _model = model;
        _anchor = anchor;
        _addToDictionary = addToDictionary;
        _active = Math.Max(0, model.Items.ToList().FindIndex(i => i.Kind != ReviewKind.Spelling));

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "WinSpace review";
        Content = BuildContent();
        Render();

        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Finish(null);
        Loaded += (_, _) => Place();
    }

    /// <returns>The fixed text, or null when cancelled.</returns>
    internal static Task<string?> AskAsync(ReviewModel model, Native.POINT anchor, Action<string>? addToDictionary)
    {
        var card = new ReviewCard(model, anchor, addToDictionary) { Opacity = 0 };
        card.Show();
        return card._result.Task;
    }

    /// <summary>For snapshot mode.</summary>
    internal static FrameworkElement ContentForSnapshot(ReviewModel model) => (FrameworkElement)new ReviewCard(model, default, null).Content;

    // ------------------------------------------------------------------ layout

    private FrameworkElement BuildContent()
    {
        var res = Application.Current.Resources;
        var font = (FontFamily)res["UiFont"];
        var subtle = (Brush)res["SubtleTextBrush"];

        var root = new StackPanel { Width = 520 };

        // Header: title and counts.
        var header = new DockPanel { Margin = new Thickness(4, 0, 0, 10) };
        var counts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        void Count(ReviewKind kind, string label, Color color)
        {
            var n = _model.Items.Count(i => i.Kind == kind);
            if (n == 0) return;
            counts.Children.Add(new Border
            {
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(8, 2, 8, 3),
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(0x30, color.R, color.G, color.B)),
                Child = new TextBlock { Text = $"{n} {label}", FontSize = 11, FontFamily = font, Foreground = new SolidColorBrush(color) },
            });
        }
        Count(ReviewKind.Spelling, "spelling", Green);
        Count(ReviewKind.Unsure, "to check", Amber);
        Count(ReviewKind.Grammar, "grammar", Blue);
        DockPanel.SetDock(counts, Dock.Right);
        header.Children.Add(counts);
        header.Children.Add(new TextBlock
        {
            Text = "Review fixes", FontSize = 14, FontWeight = FontWeights.SemiBold, FontFamily = font,
            Foreground = (Brush)res["TextBrush"], VerticalAlignment = VerticalAlignment.Center,
        });
        root.Children.Add(header);

        // The text with its marks.
        _text.FontSize = 15;
        _text.FontFamily = font;
        _text.LineHeight = 24;
        _text.TextWrapping = TextWrapping.Wrap;
        _text.Foreground = (Brush)res["TextBrush"];
        root.Children.Add(new Border
        {
            Background = (Brush)res["CardBrush"],
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            Child = new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _text },
        });

        // What the active mark is about, and its options.
        _detail.Margin = new Thickness(2, 10, 2, 0);
        root.Children.Add(_detail);

        // Footer.
        var footer = new DockPanel { Margin = new Thickness(2, 12, 0, 0), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var cancel = Chip("Cancel", false, () => Finish(null));
        var apply = Chip("Apply all", true, () => Finish(_model.Result()));
        buttons.Children.Add(cancel);
        buttons.Children.Add(apply);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(new TextBlock
        {
            Text = "Tab next · 1–5 choose · K keep mine · Enter apply · Esc cancel",
            FontSize = 11, FontFamily = font, Foreground = subtle, VerticalAlignment = VerticalAlignment.Center,
        });
        root.Children.Add(footer);

        return new Border
        {
            Margin = new Thickness(12),
            Padding = new Thickness(14, 12, 14, 12),
            CornerRadius = new CornerRadius(12),
            Background = (Brush)res["SurfaceBrush"],
            BorderBrush = (Brush)res["StrokeBrush"],
            BorderThickness = new Thickness(1),
            Effect = (System.Windows.Media.Effects.Effect)res["PanelShadow"],
            Child = root,
        };
    }

    /// <summary>Redraws the text and the detail panel after any change.</summary>
    private void Render()
    {
        var text = _model.Text;
        _text.Inlines.Clear();
        var pos = 0;
        for (var i = 0; i < _model.Items.Count; i++)
        {
            var item = _model.Items[i];
            if (item.Start > pos) _text.Inlines.Add(new Run(text[pos..item.Start]));
            _text.Inlines.Add(Mark(item, i));
            pos = item.Start + item.Length;
        }
        if (pos < text.Length) _text.Inlines.Add(new Run(text[pos..]));
        RenderDetail();
    }

    private Inline Mark(ReviewItem item, int index)
    {
        var color = ColorOf(item);
        var shown = item.Changed ? item.Current : item.Original;
        if (shown.Length == 0) shown = "⌫"; // a deletion
        var run = new Run(shown)
        {
            Foreground = new SolidColorBrush(item.Changed ? color : Grey),
            Background = index == _active ? new SolidColorBrush(Color.FromArgb(0x38, color.R, color.G, color.B)) : Brushes.Transparent,
            FontWeight = item.Changed ? FontWeights.SemiBold : FontWeights.Normal,
        };
        var underline = new TextDecoration
        {
            Location = TextDecorationLocation.Underline,
            Pen = new Pen(new SolidColorBrush(color), 1.5) { DashStyle = item.Changed ? DashStyles.Solid : DashStyles.Dot },
            PenOffset = 2,
        };
        var link = new Hyperlink(run)
        {
            TextDecorations = new TextDecorationCollection { underline },
            Foreground = run.Foreground,
            Cursor = Cursors.Hand,
            ToolTip = item.Changed ? $"was “{item.Original}” · {item.Message}" : item.Message,
        };
        link.Click += (_, _) =>
        {
            _active = index;
            Render();
        };
        return link;
    }

    private void RenderDetail()
    {
        _detail.Children.Clear();
        if (_model.Items.Count == 0) return;
        var res = Application.Current.Resources;
        var font = (FontFamily)res["UiFont"];
        var item = _model.Items[_active];
        var color = ColorOf(item);

        var line = new TextBlock { FontSize = 12, FontFamily = font, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 6) };
        line.Inlines.Add(new Run($"{_active + 1}/{_model.Items.Count}  ") { Foreground = (Brush)res["SubtleTextBrush"] });
        line.Inlines.Add(new Run(item.Message) { Foreground = new SolidColorBrush(color) });
        _detail.Children.Add(line);

        var options = new WrapPanel();
        for (var c = 0; c < item.Choices.Count; c++)
        {
            var choice = c;
            var label = item.Choices[c].Length == 0 ? "(remove)" : item.Choices[c];
            options.Children.Add(Chip($"{c + 1}  {label}", item.Selected == c, () => Choose(choice)));
        }
        options.Children.Add(Chip($"K  keep “{item.Original}”", item.Selected == -1, () => Choose(-1)));
        if (item.Kind is ReviewKind.Spelling or ReviewKind.Unsure && _addToDictionary is not null)
            options.Children.Add(Chip("Add to dictionary", false, () =>
            {
                _addToDictionary(item.Original.Trim());
                Choose(-1);
            }));
        _detail.Children.Add(options);
    }

    private static Color ColorOf(ReviewItem item) => item.Kind switch
    {
        ReviewKind.Spelling => Green,
        ReviewKind.Unsure => Amber,
        _ => Blue,
    };

    private static Button Chip(string text, bool selected, Action onClick)
    {
        var res = Application.Current.Resources;
        var b = new Button
        {
            Style = (Style)res["FlatButton"],
            Margin = new Thickness(0, 0, 6, 6),
            Padding = new Thickness(10, 5, 10, 5),
            Background = selected ? (Brush)res["AccentBrush"] : (Brush)res["CardBrush"],
            Content = new TextBlock
            {
                Text = text, FontSize = 12, FontFamily = (FontFamily)res["UiFont"],
                Foreground = selected ? Brushes.White : (Brush)res["TextBrush"],
            },
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    // ------------------------------------------------------------------ behaviour

    private void Choose(int choice)
    {
        _model.Items[_active].Selected = choice;
        // Move on to the next mark that is not a sure fix, so a few key presses get through everything.
        var next = Enumerable.Range(_active + 1, _model.Items.Count - _active - 1).FirstOrDefault(i => _model.Items[i].Kind != ReviewKind.Spelling, -1);
        if (next >= 0) _active = next;
        Render();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var count = _model.Items.Count;
        var n = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        if (e.Key == Key.Tab && count > 0)
        {
            var back = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            _active = (_active + (back ? count - 1 : 1)) % count;
            Render();
        }
        else if (n >= 0 && count > 0 && n < _model.Items[_active].Choices.Count) Choose(n);
        else if (e.Key == Key.K && count > 0) Choose(-1);
        else if (e.Key == Key.Enter) Finish(_model.Result());
        else if (e.Key == Key.Escape) Finish(null);
        else return;
        e.Handled = true;
    }

    private void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.GetWindowRect(hwnd, out var rect);
        int w = rect.Right - rect.Left, h = rect.Bottom - rect.Top;
        var work = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(_anchor.X, _anchor.Y)).WorkingArea;
        var x = Math.Clamp(_anchor.X - 24, work.Left, Math.Max(work.Left, work.Right - w));
        var y = _anchor.Y + 4;
        if (y + h > work.Bottom) y = _anchor.Y - h - 28;
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - h));
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
        Opacity = 1;
        Native.ForceForeground(hwnd);
        Activate();
        Focus();
    }

    private void Finish(string? result)
    {
        if (!_result.TrySetResult(result)) return;
        Close();
    }
}
