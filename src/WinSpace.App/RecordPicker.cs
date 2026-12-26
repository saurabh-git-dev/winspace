using System;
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
/// Picks what to record: a see-through layer over all displays. Drag a box (it may cross displays), or click to
/// take the whole display under the mouse. Esc or right-click cancels.
/// </summary>
internal sealed class RecordPicker : Window
{
    private static readonly Brush Accent = (Brush)Application.Current.FindResource("AccentBrush");
    private static readonly Brush RecordRed = new SolidColorBrush(Color.FromRgb(0xF0, 0x4E, 0x4E));

    private readonly Action<PixelRect, bool> _picked; // area in screen coordinates, whole display?
    private readonly bool _displayOnly; // "Full screen": a click picks the display; no dragging
    private readonly PixelRect[] _displays;
    private readonly PixelRect _all; // every display together: the layer covers this
    private readonly System.Windows.Shapes.Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)), IsHitTestVisible = false };
    private readonly Border _box = new() { BorderBrush = RecordRed, BorderThickness = new Thickness(2), IsHitTestVisible = false };
    private readonly Border _display = new() { BorderBrush = Accent, BorderThickness = new Thickness(3), IsHitTestVisible = false };
    private readonly Border _sizeTag;
    private readonly Border _hint;
    private readonly TextBlock _sizeText = new() { Foreground = Brushes.White, FontSize = 12, FontFamily = new FontFamily("Cascadia Mono, Consolas") };
    private readonly Canvas _canvas = new();
    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(80) };

    private PixelRect _hover; // the display under the mouse, screen coordinates
    private Point? _dragStart; // physical pixels, relative to the layer
    private Point _dragNow;
    private bool _done;

    public RecordPicker(Action<PixelRect, bool> picked, bool displayOnly = false)
    {
        _picked = picked;
        _displayOnly = displayOnly;
        _displays = Forms.Screen.AllScreens.Select(s => new PixelRect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)).ToArray();
        _all = RecordingMath.Union(_displays);
        Title = "WinSpace recording";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = displayOnly ? Cursors.Hand : Cursors.Cross;
        // Nearly invisible, but still catches the mouse everywhere.
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");

        _sizeTag = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1C, 0x1C, 0x20)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3),
            Child = _sizeText,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        var many = _displays.Length > 1;
        _hint = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1C, 0x1C, 0x20)),
            BorderBrush = (Brush)Application.Current.FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 8, 14, 8),
            IsHitTestVisible = false,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = RecordRed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) },
                    new TextBlock
                    {
                        Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)),
                        FontSize = 13,
                        TextAlignment = TextAlignment.Center,
                        Text = displayOnly
                            ? "Click a display to record it  ·  Esc to cancel"
                            : "Drag to record an area" + (many ? " (it can cross displays)" : "") + "  ·  Click for the whole display  ·  Esc to cancel",
                    },
                },
            },
        };

        _canvas.Children.Add(_display);
        _canvas.Children.Add(_box);
        _canvas.Children.Add(_sizeTag);
        _canvas.Children.Add(_hint);
        Content = new Grid { Children = { _dim, _canvas } };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowDisplayAffinity(hwnd, Native.WDA_EXCLUDEFROMCAPTURE);
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, _all.X, _all.Y, _all.Width, _all.Height, Native.SWP_SHOWWINDOW);
        };
        Loaded += (_, _) =>
        {
            Activate();
            Native.ForceForeground(new WindowInteropHelper(this).Handle);
            Focus();
            FollowMouse();
        };
        SizeChanged += (_, _) => Redraw();
        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonUp += (_, _) => Cancel();
        KeyDown += OnKey;
        Deactivated += (_, _) => Cancel();
        _follow.Tick += (_, _) => FollowMouse();
        _follow.Start();
        Closed += (_, _) => _follow.Stop();
    }

    /// <summary>Physical pixels per WPF unit.</summary>
    private double Scale => ActualWidth > 0 ? _all.Width / ActualWidth : 1;

    private void FollowMouse()
    {
        if (_dragStart is not null) return;
        Native.GetCursorPos(out var p);
        var i = RecordingMath.WindowAt(_displays, p.X, p.Y);
        var hover = i >= 0 ? _displays[i] : _displays[0];
        if (hover == _hover) return;
        _hover = hover;
        Redraw();
    }

    private Point Physical(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        return new Point(p.X * Scale, p.Y * Scale);
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_displayOnly)
        {
            PickDisplay();
            return;
        }
        _dragStart = _dragNow = Physical(e);
        CaptureMouse();
        Redraw();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is null) return;
        _dragNow = Physical(e);
        Redraw();
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragStart is not { } start) return;
        ReleaseMouseCapture();
        var end = Physical(e);
        _dragStart = null;
        if (RecordingMath.IsClick(start.X, start.Y, end.X, end.Y))
        {
            PickDisplay();
            return;
        }
        var local = RecordingMath.Fit(RectMath.FromDrag(start.X, start.Y, end.X, end.Y, _all.Width, _all.Height), _all.Width, _all.Height);
        Pick(new PixelRect(_all.X + local.X, _all.Y + local.Y, local.Width, local.Height), whole: false);
    }

    private void PickDisplay()
    {
        var whole = RecordingMath.Whole(_hover.Width, _hover.Height);
        Pick(new PixelRect(_hover.X, _hover.Y, whole.Width, whole.Height), whole: true);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Cancel();
        else if (e.Key is Key.Enter or Key.Space) PickDisplay();
    }

    /// <summary>A screen rectangle in this layer's WPF units.</summary>
    private Rect Local(PixelRect r)
    {
        var s = Scale;
        return new Rect((r.X - _all.X) / s, (r.Y - _all.Y) / s, r.Width / s, r.Height / s);
    }

    private void Redraw()
    {
        if (ActualWidth <= 0) return;
        var all = new Rect(0, 0, ActualWidth, ActualHeight);
        var hover = Local(_hover);

        // The hint sits at the top of the display under the mouse.
        _hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_hint, hover.X + (hover.Width - _hint.DesiredSize.Width) / 2);
        Canvas.SetTop(_hint, hover.Y + 24);

        if (_dragStart is not { } start)
        {
            // Not dragging: the display under the mouse is the target.
            _dim.Data = new RectangleGeometry(all);
            _dim.Fill = new SolidColorBrush(Color.FromArgb(0x33, 0, 0, 0));
            Canvas.SetLeft(_display, hover.X);
            Canvas.SetTop(_display, hover.Y);
            _display.Width = hover.Width;
            _display.Height = hover.Height;
            _display.Visibility = Visibility.Visible;
            _box.Visibility = _sizeTag.Visibility = Visibility.Collapsed;
            return;
        }

        var area = RectMath.FromDrag(start.X, start.Y, _dragNow.X, _dragNow.Y, _all.Width, _all.Height);
        var s = Scale;
        var r = new Rect(area.X / s, area.Y / s, area.Width / s, area.Height / s);
        _dim.Fill = new SolidColorBrush(Color.FromArgb(0x73, 0, 0, 0));
        _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(r));
        _display.Visibility = Visibility.Collapsed;
        _box.Visibility = _sizeTag.Visibility = Visibility.Visible;
        Canvas.SetLeft(_box, r.X - 2);
        Canvas.SetTop(_box, r.Y - 2);
        _box.Width = r.Width + 4;
        _box.Height = r.Height + 4;
        var crosses = RecordingMath.DisplayHolding(new PixelRect(_all.X + area.X, _all.Y + area.Y, area.Width, area.Height), _displays) < 0;
        _sizeText.Text = $"{area.Width} × {area.Height}" + (crosses && _displays.Length > 1 ? "  ·  across displays" : "");
        _sizeTag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var tagTop = r.Bottom + 8 + _sizeTag.DesiredSize.Height > ActualHeight ? r.Y - _sizeTag.DesiredSize.Height - 8 : r.Bottom + 8;
        Canvas.SetLeft(_sizeTag, Math.Max(0, r.X));
        Canvas.SetTop(_sizeTag, Math.Max(0, tagTop));
    }

    private void Pick(PixelRect area, bool whole)
    {
        if (_done) return;
        _done = true;
        Close();
        _picked(area, whole);
    }

    private void Cancel()
    {
        if (_done) return;
        _done = true;
        Close();
    }
}
