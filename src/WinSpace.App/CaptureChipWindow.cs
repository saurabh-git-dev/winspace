using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// After a screenshot or a recording: a small card that drops in at the top of the screen with the
/// picture, while the capture itself flies up and shrinks into it. It goes away on its own after a few
/// seconds, but stays while the mouse is on it. Screenshot: Edit; recording: Play; both Copy and Folder.
/// </summary>
internal sealed class CaptureChipWindow : Window
{
    private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TRANSPARENT = 0x20;

    private static CaptureChipWindow? _current;

    private readonly DispatcherTimer _timer = new();
    private readonly Border _card;
    private readonly FrameworkElement _thumbBox;
    private readonly FrameworkElement _thumbContent;
    private readonly TranslateTransform _slide = new();
    private readonly bool _video;
    private readonly PixelRect _work;
    private readonly PixelRect? _source;
    private readonly ImageSource _picture;
    private bool _closing;

    /// <summary>Hides the chip that's up, if any (a new capture is starting: keep it out of the picture).</summary>
    public static void Dismiss() => _current?.Hide(fast: true);

    /// <summary>Shows the chip for a capture that just finished.</summary>
    /// <param name="source">Where the capture was on screen, in pixels; the picture flies in from there.</param>
    public static void Show(ImageSource picture, bool video, string title, string detail, PixelRect? source,
        Action main, Action copy, Action folder)
    {
        _current?.Hide(fast: true);
        Native.GetCursorPos(out var cursor);
        var at = source is { Width: > 0 } s ? new System.Drawing.Point(s.X + s.Width / 2, s.Y + s.Height / 2) : new System.Drawing.Point(cursor.X, cursor.Y);
        var w = System.Windows.Forms.Screen.FromPoint(at).WorkingArea;
        var chip = new CaptureChipWindow(picture, video, title, detail, new PixelRect(w.X, w.Y, w.Width, w.Height), source, main, copy, folder);
        _current = chip;
        chip.Show();
    }

    private CaptureChipWindow(ImageSource picture, bool video, string title, string detail, PixelRect work, PixelRect? source,
        Action main, Action copy, Action folder)
    {
        _picture = picture;
        _video = video;
        _work = work;
        _source = source;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = Res<FontFamily>("UiFont");
        Title = "WinSpace capture";

        // The picture: rounded, fitted whole. Recordings get a play mark on top.
        var image = new Image { Source = picture, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var thumb = new Grid();
        thumb.Children.Add(image);
        if (video)
        {
            thumb.Children.Add(new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "\uE768", FontFamily = Res<FontFamily>("IconFont"), FontSize = 13, Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0),
                },
            });
        }
        thumb.Opacity = 0; // shown when the flying picture lands
        _thumbContent = thumb;
        var thumbButton = new Button
        {
            Style = Res<Style>("FlatButton"), Padding = new Thickness(0), Cursor = Cursors.Hand, ToolTip = video ? "Play" : "Edit",
            Content = new Border
            {
                Width = ThumbWidth, Height = ThumbHeight, CornerRadius = new CornerRadius(6), ClipToBounds = true,
                Background = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)), Child = thumb,
            },
        };
        thumbButton.Click += (_, _) => Run(main);
        _thumbBox = thumbButton;

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 10, 0), MinWidth = 120 };
        text.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Res<Brush>("TextBrush") });
        text.Children.Add(new TextBlock
        {
            Text = detail, FontSize = 11, Foreground = Res<Brush>("SubtleTextBrush"), Margin = new Thickness(0, 2, 0, 0),
            MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(ActionButton(video ? "\uE768" : "\uE70F", video ? "Play" : "Edit", main, accent: true));
        actions.Children.Add(ActionButton("\uE8C8", "Copy", copy));
        actions.Children.Add(ActionButton("\uE838", "Show in folder", folder));
        actions.Children.Add(ActionButton("\uE8BB", "Close", () => Hide(fast: false), small: true));

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(thumbButton);
        row.Children.Add(text);
        row.Children.Add(actions);

        _card = new Border
        {
            Margin = new Thickness(14, 0, 14, 18), // room for the shadow
            Padding = new Thickness(8, 8, 8, 8),
            CornerRadius = new CornerRadius(12),
            Background = Res<Brush>("SurfaceBrush"),
            BorderBrush = Res<Brush>("StrokeBrush"),
            BorderThickness = new Thickness(1),
            Effect = Res<System.Windows.Media.Effects.Effect>("PanelShadow"),
            Child = row,
            RenderTransform = _slide,
            Opacity = 0,
        };
        Content = _card;

        _timer.Interval = CaptureChip.HideAfter(video);
        _timer.Tick += (_, _) => Hide(fast: false);
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) =>
        {
            if (_closing) return;
            _timer.Interval = CaptureChip.AfterLeave;
            _timer.Start();
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(hwnd, WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        };
        Loaded += (_, _) => Arrive();
        Closed += (_, _) =>
        {
            _timer.Stop();
            if (_current == this) _current = null;
        };
    }

    private const double ThumbWidth = 120, ThumbHeight = 68;

    /// <summary>Places the card, slides it down, and flies the capture into its picture.</summary>
    private void Arrive()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.GetWindowRect(hwnd, out var r);
        var place = CaptureChip.Place(_work, r.Right - r.Left, r.Bottom - r.Top);
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, place.X, place.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

        // Slide down out of the top edge while fading in.
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-24, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        _card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));

        // Where the picture sits on screen once the card has landed (the slide isn't counted: it ends at 0).
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            try
            {
                var scale = VisualTreeHelper.GetDpi(this);
                Native.GetWindowRect(hwnd, out var now);
                var offset = _thumbBox.TranslatePoint(new Point(0, 0), _card);
                var cardAt = _card.TranslatePoint(new Point(0, 0), this);
                var box = new PixelRect(
                    now.Left + (int)Math.Round((cardAt.X + offset.X) * scale.DpiScaleX),
                    now.Top + (int)Math.Round((cardAt.Y - _slide.Y + offset.Y) * scale.DpiScaleY),
                    (int)Math.Round(ThumbWidth * scale.DpiScaleX), (int)Math.Round(ThumbHeight * scale.DpiScaleY));
                var (iw, ih) = PixelSize(_picture);
                var target = CaptureChip.Fit(iw, ih, box);
                var start = CaptureChip.Start(_source, _work, iw, ih);
                FlyIn.Run(_picture, start, target, Landed);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Landed();
            }
        });
        _timer.Start();
    }

    private void Landed() =>
        _thumbContent.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(90)));

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        Hide(fast: true);
    }

    /// <summary>Slides back up and closes; fast skips the animation (a new capture, or an action was picked).</summary>
    private void Hide(bool fast)
    {
        if (_closing) return;
        _closing = true;
        _timer.Stop();
        if (fast)
        {
            Close();
            return;
        }
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -20, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) => Close();
        _card.BeginAnimation(OpacityProperty, fade);
    }

    private Button ActionButton(string glyph, string tip, Action click, bool accent = false, bool small = false)
    {
        var b = new Button
        {
            Style = Res<Style>("FlatButton"), Width = small ? 28 : 34, Height = small ? 28 : 34, ToolTip = tip, Margin = new Thickness(2, 0, 0, 0),
            Content = new TextBlock
            {
                Text = glyph, FontFamily = Res<FontFamily>("IconFont"), FontSize = small ? 10 : 14,
                Foreground = accent ? Res<Brush>("AccentBrush") : Res<Brush>(small ? "SubtleTextBrush" : "TextBrush"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        if (tip == "Close") b.Click += (_, _) => click();
        else b.Click += (_, _) => Run(click);
        return b;
    }

    private static (int W, int H) PixelSize(ImageSource image) => image switch
    {
        System.Windows.Media.Imaging.BitmapSource b => (b.PixelWidth, b.PixelHeight),
        _ => ((int)image.Width, (int)image.Height),
    };

    private static T Res<T>(string key) => (T)Application.Current.Resources[key];

    /// <summary>The capture flying from where it was into the card's picture: a click-through layer drawn just for that.</summary>
    private static class FlyIn
    {
        private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(480);

        public static void Run(ImageSource picture, PixelRect from, PixelRect to, Action landed)
        {
            var area = CaptureChip.Around(from, to);
            var image = new Image { Source = picture, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var frame = new Border
            {
                Child = image, ClipToBounds = true, CornerRadius = new CornerRadius(4),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.45 },
            };
            var canvas = new Canvas();
            canvas.Children.Add(frame);
            var window = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
                ShowActivated = false, Topmost = true, ResizeMode = ResizeMode.NoResize, Content = canvas, Title = "WinSpace capture",
                Left = -32000, Top = -32000, Width = 1, Height = 1,
            };
            window.SourceInitialized += (_, _) =>
                Native.AddExStyle(new WindowInteropHelper(window).Handle, WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT);

            var started = DateTime.MinValue;
            var done = false;
            void Place(PixelRect r, DpiScale dpi)
            {
                Canvas.SetLeft(frame, (r.X - area.X) / dpi.DpiScaleX);
                Canvas.SetTop(frame, (r.Y - area.Y) / dpi.DpiScaleY);
                frame.Width = Math.Max(1, r.Width / dpi.DpiScaleX);
                frame.Height = Math.Max(1, r.Height / dpi.DpiScaleY);
            }
            void Finish()
            {
                if (done) return;
                done = true;
                CompositionTarget.Rendering -= Frame;
                landed();
                window.Close();
            }
            void Frame(object? sender, EventArgs e)
            {
                if (started == DateTime.MinValue) started = DateTime.UtcNow;
                var t = (DateTime.UtcNow - started).TotalMilliseconds / Duration.TotalMilliseconds;
                Place(CaptureChip.At(from, to, CaptureChip.Ease(t)), VisualTreeHelper.GetDpi(window));
                if (t >= 1) Finish();
            }
            window.Loaded += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, area.X, area.Y, area.Width, area.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
                Place(from, VisualTreeHelper.GetDpi(window));
                CompositionTarget.Rendering += Frame;
            };
            // Never leave it on screen, whatever happens.
            var guard = new DispatcherTimer { Interval = Duration + TimeSpan.FromSeconds(1) };
            guard.Tick += (_, _) =>
            {
                guard.Stop();
                Finish();
            };
            guard.Start();
            try
            {
                window.Show();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Finish();
            }
        }
    }
}
