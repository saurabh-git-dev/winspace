using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinSpace.Core;
using Drawing = System.Drawing;

namespace WinSpace;

/// <summary>
/// Freezes every display the moment it opens and shows a box centred on the cursor. The box follows the mouse
/// anywhere, from one display to another or across both; a click saves exactly that area.
/// </summary>
public partial class CaptureOverlay : Window
{
    private readonly AppController _controller;
    private readonly Drawing.Bitmap _frozen;
    private readonly PixelRect _screen; // all displays together, physical pixels
    private readonly PixelRect _startDisplay; // the display the cursor was on, relative to _screen: the hint sits there
    private int _boxW;
    private int _boxH;
    private int _cursorX; // physical pixels, relative to the monitor
    private int _cursorY;
    private bool _done;

    public CaptureOverlay(AppController controller)
    {
        _controller = controller;
        InitializeComponent();

        Native.GetCursorPos(out var cursor);
        var displays = System.Windows.Forms.Screen.AllScreens.Select(s => new PixelRect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)).ToArray();
        _screen = RecordingMath.Union(displays);
        var start = System.Windows.Forms.Screen.FromPoint(new Drawing.Point(cursor.X, cursor.Y)).Bounds;
        _startDisplay = new PixelRect(start.X - _screen.X, start.Y - _screen.Y, start.Width, start.Height);
        var bounds = new Drawing.Rectangle(_screen.X, _screen.Y, _screen.Width, _screen.Height);
        _cursorX = cursor.X - bounds.X;
        _cursorY = cursor.Y - bounds.Y;
        _boxW = controller.Config.Screenshot.Width;
        _boxH = controller.Config.Screenshot.Height;

        _frozen = new Drawing.Bitmap(bounds.Width, bounds.Height, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(_frozen))
            g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
        Frozen.Source = ToBitmapSource(_frozen);

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, _screen.X, _screen.Y, _screen.Width, _screen.Height, Native.SWP_SHOWWINDOW);
        };
        Loaded += (_, _) =>
        {
            Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
            Focus();
            Redraw();
        };
        SizeChanged += (_, _) => Redraw();
        MouseMove += OnMouseMove;
        MouseWheel += OnWheel;
        MouseLeftButtonUp += (_, _) => Save();
        MouseRightButtonUp += (_, _) => Cancel();
        KeyDown += OnKey;
        Deactivated += (_, _) => Cancel();
        Closed += (_, _) => _frozen.Dispose();
    }

    /// <summary>Physical pixels per WPF unit in this window.</summary>
    private double Scale => ActualWidth > 0 ? _screen.Width / ActualWidth : 1;

    private PixelRect CurrentBox() =>
        CaptureMath.CenterOn(_cursorX, _cursorY, _boxW, _boxH, new PixelRect(0, 0, _screen.Width, _screen.Height));

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        _cursorX = (int)Math.Round(p.X * Scale);
        _cursorY = (int)Math.Round(p.Y * Scale);
        Redraw();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        var notches = e.Delta / 120;
        if (notches == 0) notches = Math.Sign(e.Delta);
        var widthOnly = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var heightOnly = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        (_boxW, _boxH) = CaptureMath.Resize(_boxW, _boxH, notches, widthOnly, heightOnly);
        _boxW = Math.Min(_boxW, _screen.Width);
        _boxH = Math.Min(_boxH, _screen.Height);
        Redraw();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Cancel(); break;
            case Key.Enter or Key.Space: Save(); break;
            case Key.Add or Key.OemPlus: OnWheelKeys(1); break;
            case Key.Subtract or Key.OemMinus: OnWheelKeys(-1); break;
        }
    }

    private void OnWheelKeys(int notches)
    {
        (_boxW, _boxH) = CaptureMath.Resize(_boxW, _boxH, notches);
        Redraw();
    }

    private void Redraw()
    {
        if (ActualWidth <= 0) return;
        var box = CurrentBox();
        var s = Scale;
        var r = new Rect(box.X / s, box.Y / s, box.Width / s, box.Height / s);

        Dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)), new RectangleGeometry(r));

        System.Windows.Controls.Canvas.SetLeft(Box, r.X - 2);
        System.Windows.Controls.Canvas.SetTop(Box, r.Y - 2);
        Box.Width = r.Width + 4;
        Box.Height = r.Height + 4;

        SizeText.Text = $"{box.Width} × {box.Height}";
        SizeTag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var tagTop = r.Bottom + 8 + SizeTag.DesiredSize.Height > ActualHeight ? r.Y - SizeTag.DesiredSize.Height - 8 : r.Bottom + 8;
        System.Windows.Controls.Canvas.SetLeft(SizeTag, Math.Max(0, r.X));
        System.Windows.Controls.Canvas.SetTop(SizeTag, Math.Max(0, tagTop));

        // The hint stays at the top of the display you started on, not across the join between displays.
        Hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Hint.Margin = new Thickness(Math.Max(0, (_startDisplay.X + _startDisplay.Width / 2.0) / s - Hint.DesiredSize.Width / 2), _startDisplay.Y / s + 24, 0, 0);
    }

    private void Save()
    {
        if (_done) return;
        _done = true;
        var box = CurrentBox();
        try
        {
            using var cropped = _frozen.Clone(new Drawing.Rectangle(box.X, box.Y, box.Width, box.Height), _frozen.PixelFormat);
            var folder = _controller.ScreenshotFolder;
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, CaptureMath.FileName(DateTime.Now));
            cropped.Save(file, Drawing.Imaging.ImageFormat.Png);
            if (_controller.Config.Screenshot.CopyToClipboard)
                Clipboard.SetImage(ToBitmapSource(cropped));
            _controller.OnCaptured(file, new PixelRect(_screen.X + box.X, _screen.Y + box.Y, box.Width, box.Height));
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            _controller.Notify("Screenshot failed", ex.Message);
        }
        Close();
    }

    private void Cancel()
    {
        if (_done) return;
        _done = true;
        Close();
    }

    private static BitmapSource ToBitmapSource(Drawing.Bitmap bitmap)
    {
        var hBitmap = bitmap.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            Native.DeleteObject(hBitmap);
        }
    }
}
