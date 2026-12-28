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
/// seconds (a thin line counts down), but stays while the mouse is on it. Over the picture on hover:
/// Edit (screenshot) or Play (recording), and Show in folder.
/// </summary>
internal sealed class CaptureChipWindow : Window
{
    private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TRANSPARENT = 0x20;

    private static CaptureChipWindow? _current;

    private const double CardWidth = 184, MinCardHeight = 72, MaxCardHeight = 120, Radius = 10;

    private readonly DispatcherTimer _timer = new();
    private readonly Border _card;
    private readonly FrameworkElement _thumbBox;
    private readonly FrameworkElement _thumbContent;
    private readonly ScaleTransform _countdown = new(1, 1);
    private readonly TranslateTransform _slide = new();
    private readonly double _cardHeight;
    private readonly PixelRect _work;
    private readonly PixelRect? _source;
    private readonly ImageSource _picture;
    private bool _closing;

    /// <summary>Hides the card that's up, if any (a new capture is starting: keep it out of the picture).</summary>
    public static void Dismiss() => _current?.Hide(fast: true);

    /// <summary>Shows the card for a capture that just finished.</summary>
    /// <param name="label">The small line over the picture: size for a screenshot, length and size for a recording.</param>
    /// <param name="source">Where the capture was on screen, in pixels; the picture flies in from there.</param>
    public static void Show(ImageSource picture, bool video, string label, PixelRect? source, Action main, Action folder)
    {
        _current?.Hide(fast: true);
        Native.GetCursorPos(out var cursor);
        var at = source is { Width: > 0 } s ? new System.Drawing.Point(s.X + s.Width / 2, s.Y + s.Height / 2) : new System.Drawing.Point(cursor.X, cursor.Y);
        var w = System.Windows.Forms.Screen.FromPoint(at).WorkingArea;
        var chip = new CaptureChipWindow(picture, video, label, new PixelRect(w.X, w.Y, w.Width, w.Height), source, main, folder);
        _current = chip;
        chip.Show();
    }

    private CaptureChipWindow(ImageSource picture, bool video, string label, PixelRect work, PixelRect? source, Action main, Action folder)
    {
        _picture = picture;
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

        // The card takes the picture's shape, within limits; anything outside them is letterboxed.
        var (iw, ih) = PixelSize(picture);
        _cardHeight = Math.Clamp(ih > 0 && iw > 0 ? CardWidth * ih / iw : 104, MinCardHeight, MaxCardHeight);

        var image = new Image { Source = picture, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var content = new Grid();
        content.Children.Add(image);
        if (video) content.Children.Add(RoundGlyph("\uE768", 28, 12, Color.FromArgb(0x99, 0, 0, 0), Brushes.White));
        content.Opacity = 0; // shown when the flying picture lands
        _thumbContent = content;

        // A soft shade along the bottom with the label, and a thin line counting down to when it goes.
        var shade = new Border
        {
            Height = 30, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xA0, 0, 0, 0), 90),
            Child = new TextBlock
            {
                Text = label, FontSize = 11, Foreground = Brushes.White, Margin = new Thickness(9, 0, 9, 7),
                VerticalAlignment = VerticalAlignment.Bottom, TextTrimming = TextTrimming.CharacterEllipsis,
            },
        };
        var line = new Border
        {
            Height = 2, VerticalAlignment = VerticalAlignment.Bottom, Background = Res<Brush>("AccentBrush"), IsHitTestVisible = false,
            RenderTransform = _countdown, RenderTransformOrigin = new Point(0, 0.5),
        };

        // On hover: a dim layer with the two actions.
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(ActionButton(video ? "\uE768" : "\uE70F", video ? "Play" : "Edit", main, accent: true));
        actions.Children.Add(ActionButton("\uE838", "Show in folder", folder, accent: false));
        var hover = new Grid { Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), Opacity = 0 };
        hover.Children.Add(actions);
        // A small × in the corner closes it now.
        var close = new Button
        {
            Style = Res<Style>("FlatButton"), Padding = new Thickness(0), ToolTip = "Close", Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 5, 0),
            Content = RoundGlyph("\uE8BB", 20, 8, Color.FromArgb(0x99, 0, 0, 0), Brushes.White),
        };
        close.Click += (_, _) => Hide(fast: false);
        hover.Children.Add(close);

        var face = new Grid { Width = CardWidth, Height = _cardHeight, Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x1C, 0x1C, 0x1C)), Cursor = Cursors.Hand };
        face.Children.Add(content);
        face.Children.Add(shade);
        face.Children.Add(line);
        face.Children.Add(hover);
        face.Clip = new RectangleGeometry(new Rect(0, 0, CardWidth, _cardHeight), Radius, Radius);
        face.ToolTip = video ? "Play" : "Edit";
        face.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && InsideButton(d)) return;
            Run(main);
        };
        face.MouseEnter += (_, _) =>
        {
            hover.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
            shade.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));
        };
        face.MouseLeave += (_, _) =>
        {
            hover.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)));
            shade.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        };
        _thumbBox = face;

        // A faint light rim, and a soft drop shadow all around (deeper below) that sets it off any screen,
        // with room in the window for the shadow to fade out.
        var rim = new Border
        {
            CornerRadius = new CornerRadius(Radius + 1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Child = face,
        };
        _card = new Border
        {
            Margin = new Thickness(28, 16, 28, 38),
            CornerRadius = new CornerRadius(Radius + 1),
            Effect = CardShadow(),
            Child = rim,
            RenderTransform = _slide,
            Opacity = 0,
        };
        Content = _card;

        _timer.Interval = CaptureChip.HideAfter(video);
        _timer.Tick += (_, _) => Hide(fast: false);
        MouseEnter += (_, _) =>
        {
            _timer.Stop();
            _countdown.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
        };
        MouseLeave += (_, _) =>
        {
            if (_closing) return;
            _timer.Interval = CaptureChip.AfterLeave;
            _timer.Start();
            _countdown.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0, CaptureChip.AfterLeave));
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

    /// <summary>Places the card, slides it down, and flies the capture into its picture.</summary>
    private void Arrive()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.GetWindowRect(hwnd, out var r);
        var place = CaptureChip.Place(_work, r.Right - r.Left, r.Bottom - r.Top);
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, place.X, place.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

        // Nothing shows yet: the card appears only when the flying picture lands in its place.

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
                    (int)Math.Round(CardWidth * scale.DpiScaleX), (int)Math.Round(_cardHeight * scale.DpiScaleY));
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
    }

    /// <summary>The picture has landed: the card shows around it (the picture already in place) and the countdown starts.</summary>
    private void Landed()
    {
        if (_closing) return;
        _thumbContent.Opacity = 1;
        _card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(70)));
        _timer.Start();
        _countdown.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0, _timer.Interval));
    }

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

    private Button ActionButton(string glyph, string tip, Action click, bool accent)
    {
        var face = RoundGlyph(glyph, 34, 15, accent ? ((SolidColorBrush)Res<Brush>("AccentBrush")).Color : Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF),
            accent ? Res<Brush>("OnAccentBrush") : Brushes.White);
        face.Margin = new Thickness(6, 0, 6, 0);
        var b = new Button { Style = Res<Style>("FlatButton"), Padding = new Thickness(0), ToolTip = tip, Content = face, Cursor = Cursors.Hand };
        b.Click += (_, _) => Run(click);
        return b;
    }

    private static Border RoundGlyph(string glyph, double size, double fontSize, Color fill, Brush foreground) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = new SolidColorBrush(fill),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = true,
        Child = new TextBlock
        {
            Text = glyph, FontFamily = Res<FontFamily>("IconFont"), FontSize = fontSize, Foreground = foreground,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = glyph == "\uE768" ? new Thickness(2, 0, 0, 0) : new Thickness(0),
        },
    };

    /// <summary>A soft shadow that spreads all around and falls a little deeper below.</summary>
    private static System.Windows.Media.Effects.DropShadowEffect CardShadow() => new()
    {
        BlurRadius = 30, ShadowDepth = 7, Direction = 270, Opacity = 0.55, Color = Colors.Black,
        RenderingBias = System.Windows.Media.Effects.RenderingBias.Quality,
    };

    private static bool InsideButton(DependencyObject? d)
    {
        for (; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is Button) return true;
        return false;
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
                Child = image, ClipToBounds = true, CornerRadius = new CornerRadius(Radius),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
                Effect = CardShadow(),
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
