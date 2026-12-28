using System;
using System.Linq;
using System.Threading;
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
/// With "Improve writing" on, Improve (I) asks the local writing model for a rewrite and shows what it changed.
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
    private readonly TextBlock _title = new();
    private readonly StackPanel _counts = new();
    private readonly StackPanel _buttons = new();
    private readonly TextBlock _hint = new();
    private readonly bool _canImprove;
    private readonly CancellationTokenSource _cancel = new();
    private int _active;

    /// <summary>What the card is doing about "Improve", if anything.</summary>
    private enum Writing { None, AskDownload, Downloading, Working, Shown, Failed }
    private Writing _writing;
    private string _writingError = "";
    private System.Windows.Threading.DispatcherTimer? _progressTimer;

    private ReviewCard(ReviewModel model, Native.POINT anchor, Action<string>? addToDictionary, bool canImprove)
    {
        _model = model;
        _anchor = anchor;
        _addToDictionary = addToDictionary;
        _canImprove = canImprove;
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

    /// <returns>The fixed (or improved: see <see cref="ReviewModel.Rewrite"/>) text, or null when cancelled.</returns>
    internal static Task<string?> AskAsync(ReviewModel model, Native.POINT anchor, Action<string>? addToDictionary, bool canImprove)
    {
        var card = new ReviewCard(model, anchor, addToDictionary, canImprove) { Opacity = 0 };
        card.Show();
        return card._result.Task;
    }

    /// <summary>For snapshot mode.</summary>
    internal static FrameworkElement ContentForSnapshot(ReviewModel model)
    {
        var card = new ReviewCard(model, default, null, true);
        if (model.Rewrite is not null) card.SetWriting(Writing.Shown);
        return (FrameworkElement)card.Content;
    }

    // ------------------------------------------------------------------ layout

    private FrameworkElement BuildContent()
    {
        var res = Application.Current.Resources;
        var font = (FontFamily)res["UiFont"];
        var subtle = (Brush)res["SubtleTextBrush"];

        var root = new StackPanel { Width = 520 };

        // Header: title and counts.
        var header = new DockPanel { Margin = new Thickness(4, 0, 0, 10) };
        _counts.Orientation = Orientation.Horizontal;
        _counts.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(_counts, Dock.Right);
        header.Children.Add(_counts);
        _title.FontSize = 14;
        _title.FontWeight = FontWeights.SemiBold;
        _title.FontFamily = font;
        _title.Foreground = (Brush)res["TextBrush"];
        _title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(_title);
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
        _buttons.Orientation = Orientation.Horizontal;
        DockPanel.SetDock(_buttons, Dock.Right);
        footer.Children.Add(_buttons);
        _hint.FontSize = 11;
        _hint.FontFamily = font;
        _hint.Foreground = subtle;
        _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(_hint);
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
        RenderHeader();
        RenderFooter();
        _text.Inlines.Clear();
        if (_writing == Writing.Shown && _model.Rewrite is not null)
        {
            RenderRewrite();
            return;
        }
        var text = _model.Text;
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

    private void RenderHeader()
    {
        var font = (FontFamily)Application.Current.Resources["UiFont"];
        _counts.Children.Clear();
        void Count(string label, Color color)
        {
            _counts.Children.Add(new Border
            {
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(8, 2, 8, 3),
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(0x30, color.R, color.G, color.B)),
                Child = new TextBlock { Text = label, FontSize = 11, FontFamily = font, Foreground = new SolidColorBrush(color) },
            });
        }
        if (_writing == Writing.Shown)
        {
            _title.Text = "Improved";
            Count("trial", Grey);
            return;
        }
        _title.Text = _model.Items.Count == 0 ? "No mistakes found" : "Review fixes";
        foreach (var (kind, label, color) in new[] { (ReviewKind.Spelling, "spelling", Green), (ReviewKind.Unsure, "to check", Amber), (ReviewKind.Grammar, "grammar", Blue) })
        {
            var n = _model.Items.Count(i => i.Kind == kind);
            if (n > 0) Count($"{n} {label}", color);
        }
    }

    private void RenderFooter()
    {
        _buttons.Children.Clear();
        var busy = _writing is Writing.Downloading or Writing.Working;
        if (_canImprove && _writing is Writing.None or Writing.Failed)
            _buttons.Children.Add(Chip("✦  Improve", false, Improve));
        if (_writing == Writing.Shown)
            _buttons.Children.Add(Chip("Back to fixes", false, BackToFixes));
        _buttons.Children.Add(Chip("Cancel", false, () => Finish(null)));
        if (!busy)
            _buttons.Children.Add(Chip(_writing == Writing.Shown ? "Use this" : _model.Items.Count == 0 ? "Done" : "Apply all", true, () => Finish(_model.Result())));

        _hint.Text = _writing switch
        {
            Writing.Shown => "Enter use this · B back · Esc cancel",
            _ when _model.Items.Count == 0 => _canImprove ? "I improve · Esc close" : "Esc close",
            _ => _canImprove ? "Tab next · 1–5 choose · K keep · I improve · Enter apply" : "Tab next · 1–5 choose · K keep mine · Enter apply · Esc cancel",
        };
    }

    /// <summary>The rewrite against the fixed text: removed words struck through, new ones highlighted.</summary>
    private void RenderRewrite()
    {
        foreach (var (kind, piece) in WordDiff.Compute(_model.Fixed(), _model.Rewrite!))
        {
            switch (kind)
            {
                case DiffKind.Same:
                    _text.Inlines.Add(new Run(piece));
                    break;
                case DiffKind.Removed:
                    if (piece.Trim().Length == 0) break; // a space that went: nothing to show
                    _text.Inlines.Add(new Run(piece) { Foreground = new SolidColorBrush(Grey), TextDecorations = TextDecorations.Strikethrough });
                    break;
                case DiffKind.Added:
                    _text.Inlines.Add(new Run(piece)
                    {
                        Foreground = new SolidColorBrush(Blue),
                        Background = new SolidColorBrush(Color.FromArgb(0x26, Blue.R, Blue.G, Blue.B)),
                        FontWeight = FontWeights.SemiBold,
                    });
                    break;
            }
        }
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
        var res = Application.Current.Resources;
        var font = (FontFamily)res["UiFont"];
        if (_writing != Writing.None)
        {
            RenderWriting(font);
            return;
        }
        if (_model.Items.Count == 0) return;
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

    private void RenderWriting(FontFamily font)
    {
        var res = Application.Current.Resources;
        TextBlock Line(string text, Brush? color = null) => new()
        {
            Text = text, FontSize = 12, FontFamily = font, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 8),
            Foreground = color ?? (Brush)res["SubtleTextBrush"],
        };
        switch (_writing)
        {
            case Writing.AskDownload:
                _detail.Children.Add(Line($"Improve uses a small writing model (Qwen2.5 1.5B) that runs on this PC. It needs a one-time download of {Writer.SizeText} from Hugging Face. Your text never leaves this PC.", (Brush)res["TextBrush"]));
                var ask = new WrapPanel();
                ask.Children.Add(Chip($"Download ({Writer.SizeText})", true, StartDownload));
                ask.Children.Add(Chip("Not now", false, BackToFixes));
                _detail.Children.Add(ask);
                break;
            case Writing.Downloading:
                _detail.Children.Add(Line($"Downloading the writing model… {LocalWriter.DownloadProgress:0%} of {Writer.SizeText}. It keeps going if you close this card."));
                _detail.Children.Add(new ProgressBar { Height = 4, Maximum = 1, Value = LocalWriter.DownloadProgress, Margin = new Thickness(2, 0, 2, 8), Foreground = (Brush)res["AccentBrush"], Background = (Brush)res["CardBrush"], BorderThickness = new Thickness(0) });
                var stop = new WrapPanel();
                stop.Children.Add(Chip("Stop download", false, () => { LocalWriter.CancelDownload(); }));
                _detail.Children.Add(stop);
                break;
            case Writing.Working:
                _detail.Children.Add(Line("Improving on this PC…"));
                _detail.Children.Add(new ProgressBar { Height = 4, IsIndeterminate = true, Margin = new Thickness(2, 0, 2, 8), Foreground = (Brush)res["AccentBrush"], Background = (Brush)res["CardBrush"], BorderThickness = new Thickness(0) });
                break;
            case Writing.Shown:
                _detail.Children.Add(Line("A suggested rewrite (trial). Read it before you use it: it can change what you meant."));
                break;
            case Writing.Failed:
                _detail.Children.Add(Line(_writingError, new SolidColorBrush(Amber)));
                break;
        }
    }

    // ------------------------------------------------------------------ improve

    private void Improve()
    {
        if (!_canImprove || _writing is Writing.Downloading or Writing.Working) return;
        if (_model.Fixed().Length > Writer.MaxChars)
        {
            Fail($"Too long to improve here ({_model.Fixed().Length:N0} characters). Select a part, up to {Writer.MaxChars:N0}.");
            return;
        }
        if (LocalWriter.IsDownloading) WatchDownload();
        else if (!LocalWriter.IsDownloaded) SetWriting(Writing.AskDownload);
        else _ = RunImprove();
    }

    private void StartDownload()
    {
        _ = LocalWriter.DownloadAsync();
        WatchDownload();
    }

    /// <summary>Shows the download's progress, then improves once it's in.</summary>
    private async void WatchDownload()
    {
        SetWriting(Writing.Downloading);
        _progressTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _progressTimer.Tick += (_, _) => { if (_writing == Writing.Downloading) RenderDetail(); };
        _progressTimer.Start();
        try
        {
            await LocalWriter.DownloadAsync();
            _progressTimer.Stop();
            if (!_result.Task.IsCompleted) await RunImprove();
        }
        catch (OperationCanceledException)
        {
            _progressTimer.Stop();
            if (!_result.Task.IsCompleted) BackToFixes();
        }
        catch (Exception ex)
        {
            _progressTimer.Stop();
            Log.Error(ex);
            Fail(ex is System.IO.InvalidDataException ? ex.Message : "The download didn't finish. Check the connection and try again.");
        }
    }

    private async Task RunImprove()
    {
        SetWriting(Writing.Working);
        try
        {
            var rewrite = await LocalWriter.ImproveAsync(_model.Fixed(), _cancel.Token);
            if (_result.Task.IsCompleted) return;
            if (rewrite is null || rewrite == _model.Fixed())
            {
                Fail(rewrite is null ? "The writing model didn't come back with anything usable. Try again." : "The writing model had nothing to improve.");
                return;
            }
            _model.Rewrite = rewrite;
            SetWriting(Writing.Shown);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Error(ex);
            Fail("The writing model couldn't run on this PC.");
        }
    }

    private void BackToFixes()
    {
        _model.Rewrite = null;
        SetWriting(Writing.None);
    }

    private void Fail(string message)
    {
        _model.Rewrite = null;
        _writingError = message;
        SetWriting(Writing.Failed);
    }

    private void SetWriting(Writing state)
    {
        _writing = state;
        Render();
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
        var count = _writing == Writing.None ? _model.Items.Count : 0; // marks are only picked while they show
        var n = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        if (e.Key == Key.Tab && count > 0)
        {
            var back = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            _active = (_active + (back ? count - 1 : 1)) % count;
            Render();
        }
        else if (n >= 0 && count > 0 && n < _model.Items[_active].Choices.Count) Choose(n);
        else if (e.Key == Key.K && count > 0) Choose(-1);
        else if (e.Key == Key.I && _canImprove && _writing is Writing.None or Writing.Failed) Improve();
        else if (e.Key == Key.B && _writing is Writing.Shown or Writing.Failed or Writing.AskDownload) BackToFixes();
        else if (e.Key == Key.Enter && _writing is Writing.Downloading or Writing.Working) { }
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
        _cancel.Cancel(); // a rewrite under way stops; a download carries on for next time
        _progressTimer?.Stop();
        if (result is null) _model.Rewrite = null;
        Close();
    }
}
