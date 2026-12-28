using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// The recording controls: blinking dot and time, then Pause/Resume, Stop, microphone, PC sound and Discard.
/// They sit outside the recorded area where there is room (a row above or below, a column beside), and move
/// to whichever side of the outline the mouse touches. Never takes focus and is left out of the recording.
/// </summary>
internal sealed class RecordingHud : Window
{
    private static readonly Brush Red = Frozen(Color.FromRgb(0xF0, 0x4E, 0x4E));
    private static readonly Brush Amber = Frozen(Color.FromRgb(0xFF, 0xB0, 0x3B));
    private static Brush On => Theme.Brush("AccentBrush");

    private ScreenRecorder? _recorder; // null while Ready (area picked, not started)
    private bool _micWanted;           // sound choices made while Ready, applied on Start
    private bool _speakersWanted;
    private readonly Button _start;
    private readonly Button _stop;
    private readonly Button _discard;
    private readonly Action<string, string> _notify;
    private PixelRect _area;   // recorded area, absolute physical pixels
    private PixelRect _screen; // where the controls may go
    private readonly bool _followMouse; // only when there is an outline (not the whole display)
    private readonly TextBlock _time = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _label = new() { FontSize = 12, MaxWidth = 190, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Ellipse _dot = new() { Width = 10, Height = 10, Fill = Red, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly StackPanel _grip;
    private readonly StackPanel _row;
    private readonly Border _pill;
    private readonly Rectangle[] _dividers = { new(), new() };
    private readonly Button _pause;
    private readonly Button _mic;
    private readonly Button _speakers;
    private readonly Func<bool> _confirmSound;
    private bool _asking;
    private IntPtr _hwnd;
    private bool _vertical;
    private (HudEdge Edge, int Along)? _lastEdge;
    private int _ticks;

    public RecordingHud(Action start, Action stop, Action discard, Action<string, string> notify, Func<bool> confirmSound,
        PixelRect area, PixelRect screen, bool followMouse, bool micOn, bool speakersOn, string recordKey, string label)
    {
        _label.Text = label;
        _label.Foreground = (Brush)Application.Current.FindResource("SubtleTextBrush");
        _micWanted = micOn;
        _speakersWanted = speakersOn;
        _notify = notify;
        _confirmSound = confirmSound;
        _area = area;
        _screen = screen;
        _followMouse = followMouse;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");

        _grip = new StackPanel { Background = Brushes.Transparent, Cursor = Cursors.SizeAll, Children = { _dot, _time, _label } };
        _grip.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch (InvalidOperationException) { } };
        _grip.ToolTip = $"Recording: {label}\nDrag to move";

        _start = IconButton("\uE7C8", $"Start recording ({recordKey})", start);
        Glyph(_start).Foreground = Red;
        Glyph(_start).FontSize = 15;
        _pause = IconButton("\uE769", "Pause", TogglePause);
        _stop = IconButton("\uE71A", $"Stop and save ({recordKey})", stop);
        Glyph(_stop).Foreground = Red;
        _discard = IconButton("\uE711", "Cancel", discard);
        _mic = IconButton("\uE720", "", () => SoundClicked(mic: true));
        _speakers = IconButton("\uE767", "", () => SoundClicked(mic: false));
        foreach (var d in _dividers) d.Fill = (Brush)Application.Current.FindResource("StrokeBrush");

        _row = new StackPanel
        {
            Children = { _grip, _start, _pause, _stop, _dividers[0], _mic, _speakers, _dividers[1], _discard },
        };
        _pill = new Border
        {
            Margin = new Thickness(8),
            Background = Theme.Brush("SurfaceBrush"),
            BorderBrush = (Brush)Application.Current.FindResource("StrokeBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(17),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.45 },
            Child = _row,
        };
        Content = _pill;
        Layout(vertical: false);

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(_hwnd, Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
            Native.SetWindowDisplayAffinity(_hwnd, Native.WDA_EXCLUDEFROMCAPTURE);
        };
        _tick.Tick += (_, _) => OnTick();
        Loaded += (_, _) =>
        {
            Update();
            Place(null, 0);
            // WPF sizes and places the window once more after Loaded: place it again when that is done.
            Dispatcher.BeginInvoke(() => Place(null, 0), DispatcherPriority.ContextIdle);
            _tick.Start();
        };
        Closed += (_, _) => _tick.Stop();
    }

    /// <summary>The area was moved: stay next to it, on the same side, and say where it is now.</summary>
    public void MoveArea(PixelRect area, PixelRect screen, string label)
    {
        _area = area;
        _screen = screen;
        _label.Text = label;
        _grip.ToolTip = $"Recording: {label}\nDrag to move";
        Place(_lastEdge?.Edge, _lastEdge is { } e ? Along(e.Edge) : 0);
    }

    /// <summary>The middle of the area's side, for keeping the controls on that side after a move.</summary>
    private int Along(HudEdge edge) => edge is HudEdge.Left or HudEdge.Right ? _area.Y + _area.Height / 2 : _area.X + _area.Width / 2;

    /// <summary>Start was pressed: from now on the controls drive this recording, with the sound chosen while Ready.</summary>
    public void Attach(ScreenRecorder recorder)
    {
        _recorder = recorder;
        if (_micWanted) ToggleSound(mic: true);
        if (_speakersWanted) ToggleSound(mic: false);
        Update();
        if (_hwnd != IntPtr.Zero) Place(_lastEdge?.Edge, _lastEdge?.Along ?? 0); // the buttons changed: fit them again
    }

    private void OnTick()
    {
        if (++_ticks % 5 == 0) Update(); // twice a second
        if (!_followMouse || _hwnd == IntPtr.Zero || !Native.GetCursorPos(out var p)) return;
        Native.GetWindowRect(_hwnd, out var me);
        if (p.X >= me.Left && p.X < me.Right && p.Y >= me.Top && p.Y < me.Bottom) return; // on the controls themselves
        if (RecordingMath.EdgeUnder(_area, p.X, p.Y) is not { } hit) return;
        // Move when the mouse reaches another side, or slides well along the same one.
        if (_lastEdge is { } last && last.Edge == hit.Edge && Math.Abs(last.Along - hit.Along) < 40) return;
        Place(hit.Edge, hit.Along);
    }

    /// <summary>Lays the controls out as a row or column and moves them next to the area.</summary>
    private void Place(HudEdge? edge, int along)
    {
        if (_hwnd == IntPtr.Zero) return;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var row = MeasureAs(false, scale);
        var column = MeasureAs(true, scale);
        // gap 2: the window already has an 8 px shadow margin around the pill.
        var spot = RecordingMath.PlaceHud(_area, _screen, row, column, edge, along, gap: 2);
        Layout(spot.Vertical);
        UpdateLayout();
        _lastEdge = edge is { } e ? (e, along) : null;
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, spot.X, spot.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        // Keep WPF's idea of the position in step, so a later resize (SizeToContent) doesn't move it back.
        Left = spot.X / scale;
        Top = spot.Y / scale;
    }

    private (int W, int H) MeasureAs(bool vertical, double scale)
    {
        Layout(vertical);
        _pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var s = _pill.DesiredSize; // includes the shadow margin
        return ((int)Math.Ceiling(s.Width * scale), (int)Math.Ceiling(s.Height * scale));
    }

    private void Layout(bool vertical)
    {
        _vertical = vertical;
        var orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        _row.Orientation = orientation;
        _grip.Orientation = orientation;
        _pill.Padding = vertical ? new Thickness(4, 10, 4, 4) : new Thickness(12, 4, 4, 4);
        _time.Margin = vertical ? new Thickness(0, 6, 0, 4) : new Thickness(8, 0, 6, 0);
        _time.MinWidth = vertical ? 0 : 40;
        // A column has no room for the name: it's in the tooltip there.
        _label.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        _label.Margin = new Thickness(0, 0, 8, 0);
        foreach (var d in _dividers)
        {
            d.Width = vertical ? double.NaN : 1;
            d.Height = vertical ? 1 : double.NaN;
            d.Margin = vertical ? new Thickness(7, 4, 7, 4) : new Thickness(4, 7, 4, 7);
        }
        foreach (var child in _row.Children)
            if (child is Button b) b.Margin = vertical ? new Thickness(0, 2, 0, 0) : new Thickness(2, 0, 0, 0);
        UpdateTime();
    }

    private bool MicOn => _recorder?.MicOn ?? _micWanted;
    private bool SpeakersOn => _recorder?.SpeakersOn ?? _speakersWanted;

    private void TogglePause()
    {
        if (_recorder is null) return;
        if (_recorder.IsPaused) _recorder.Resume();
        else _recorder.Pause();
        Update();
    }

    /// <summary>A click on mic or PC sound: turning one on asks first when that's switched on in Settings.</summary>
    private async void SoundClicked(bool mic)
    {
        if (_asking) return;
        var turningOn = mic ? !MicOn : !SpeakersOn;
        if (turningOn && _confirmSound())
        {
            _asking = true;
            try
            {
                Native.GetWindowRect(_hwnd, out var r);
                if (!await SoundConfirm.AskAsync(mic, new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top))) return;
            }
            finally
            {
                _asking = false;
            }
            if (!IsVisible || (mic ? MicOn : SpeakersOn)) return; // stopped, or already on, while the box was up
        }
        ToggleSound(mic);
    }

    private void ToggleSound(bool mic)
    {
        try
        {
            if (_recorder is null)
            {
                // Ready: just remember the choice for Start.
                if (mic) _micWanted = !_micWanted;
                else _speakersWanted = !_speakersWanted;
            }
            else if (mic) _recorder.SetMic(!_recorder.MicOn);
            else _recorder.SetSpeakers(!_recorder.SpeakersOn);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            _notify(mic ? "Microphone not available" : "PC sound not available", ex.Message);
        }
        Update();
    }

    private void UpdateTime()
    {
        if (_recorder is null)
        {
            _time.Text = "Ready";
            return;
        }
        var text = RecordingMath.Elapsed(_recorder.Elapsed);
        _time.Text = _recorder.IsPaused && !_vertical ? text + " · Paused" : text; // a column has no room for the word
    }

    private void Update()
    {
        var ready = _recorder is null;
        var paused = _recorder?.IsPaused ?? false;
        UpdateTime();
        _start.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        _pause.Visibility = _stop.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        _discard.ToolTip = ready ? "Cancel" : "Discard this recording";
        _dot.Fill = ready ? (Brush)Application.Current.FindResource("SubtleTextBrush") : paused ? Amber : Red;
        _dot.Opacity = ready || paused || (int)(_recorder!.Elapsed.TotalMilliseconds / 500) % 2 == 0 ? 1 : 0.35;
        SetIcon(_pause, paused ? "\uE768" : "\uE769", paused ? "Resume" : "Pause", null, off: false);
        SetIcon(_mic, "\uE720", MicOn ? "Microphone on · click to mute" : "Microphone off · click to record your voice",
            MicOn ? On : null, off: !MicOn);
        SetIcon(_speakers, SpeakersOn ? "\uE767" : "\uE74F",
            SpeakersOn ? "PC sound on · click to leave it out" : "PC sound off · click to record what the speakers play",
            SpeakersOn ? On : null, off: false);
    }

    private static TextBlock Glyph(Button button) => (TextBlock)((Grid)button.Content).Children[0];

    private static void SetIcon(Button button, string glyph, string tooltip, Brush? color, bool off)
    {
        var grid = (Grid)button.Content;
        var text = (TextBlock)grid.Children[0];
        text.Text = glyph;
        text.Foreground = color ?? (Brush)Application.Current.FindResource("SubtleTextBrush");
        grid.Children[1].Visibility = off ? Visibility.Visible : Visibility.Collapsed; // a slash over the icon
        button.ToolTip = tooltip;
    }

    private static Button IconButton(string glyph, string tooltip, Action click)
    {
        var text = new TextBlock
        {
            Text = glyph,
            FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
            FontSize = 13,
            Foreground = (Brush)Application.Current.FindResource("SubtleTextBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var slash = new Line
        {
            X1 = 3, Y1 = 3, X2 = 15, Y2 = 15, Stroke = (Brush)Application.Current.FindResource("SubtleTextBrush"), StrokeThickness = 1.5,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = 18, Height = 18,
            Visibility = Visibility.Collapsed,
        };
        var b = new Button
        {
            Style = (Style)Application.Current.FindResource("FlatButton"),
            Width = 28,
            Height = 28,
            ToolTip = tooltip,
            Focusable = false,
            Content = new Grid { Children = { text, slash } },
        };
        b.Click += (_, _) => click();
        return b;
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

/// <summary>
/// A thin dashed red outline just outside the recorded area, left out of the recording. Its edge is a handle:
/// drag it to move the area (before Start and while recording). Inside the area, clicks go to your apps.
/// </summary>
internal sealed class RecordingFrame : Window
{
    private const int Band = 14; // physical pixels outside the area that catch the mouse
    private const int LineGap = 4; // the dashed line sits this far outside the area

    private readonly PixelRect _limits; // all displays together: the area stays inside
    private readonly Border _band;
    private readonly Rectangle _line;
    private PixelRect _area;
    private IntPtr _hwnd;
    private (int X, int Y)? _dragFrom;
    private PixelRect _dragStartArea;

    /// <summary>While dragging, with the new place of the area.</summary>
    public event Action<PixelRect>? Moving;
    /// <summary>When a drag ends.</summary>
    public event Action<PixelRect>? Moved;

    public PixelRect Area => _area;

    public RecordingFrame(PixelRect absoluteArea, PixelRect limits)
    {
        _area = absoluteArea;
        _limits = limits;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent; // fully clear: clicks pass through inside
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;

        // Nearly invisible, but it catches the mouse.
        _band = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            Cursor = Cursors.SizeAll,
            ToolTip = "Drag the edge to move the area",
        };
        _line = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0xF0, 0x4E, 0x4E)),
            StrokeThickness = 2,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            IsHitTestVisible = false,
        };
        Content = new Grid { Children = { _band, _line } };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(_hwnd, Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
            Native.SetWindowDisplayAffinity(_hwnd, Native.WDA_EXCLUDEFROMCAPTURE);
            Place();
        };
        _band.MouseLeftButtonDown += (_, e) =>
        {
            Native.GetCursorPos(out var p);
            _dragFrom = (p.X, p.Y);
            _dragStartArea = _area;
            _band.CaptureMouse();
            e.Handled = true;
        };
        _band.MouseMove += (_, _) =>
        {
            if (_dragFrom is not { } from) return;
            Native.GetCursorPos(out var p);
            var moved = RecordingMath.Move(_dragStartArea, p.X - from.X, p.Y - from.Y, _limits);
            if (moved == _area) return;
            _area = moved;
            Place();
            Moving?.Invoke(moved);
        };
        _band.MouseLeftButtonUp += (_, _) =>
        {
            if (_dragFrom is null) return;
            _dragFrom = null;
            _band.ReleaseMouseCapture();
            if (_area != _dragStartArea) Moved?.Invoke(_area);
        };
    }

    /// <summary>Sizes the window to the area plus the band, and draws the band and line in WPF units.</summary>
    private void Place()
    {
        if (_hwnd == IntPtr.Zero) return;
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, _area.X - Band, _area.Y - Band, _area.Width + Band * 2, _area.Height + Band * 2,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _band.BorderThickness = new Thickness(Band / scale);
        _line.Margin = new Thickness((Band - LineGap) / scale);
    }
}
