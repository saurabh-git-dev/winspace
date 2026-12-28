using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WinSpace.Core;
using Path = System.Windows.Shapes.Path;

namespace WinSpace;

/// <summary>Crop and mark up a screenshot, then copy it or save it back over the file.</summary>
public partial class ScreenshotEditor : Window
{
    private enum Tool { Crop, Pen, Box, Fill, Arrow, Highlight }

    private readonly AppController _controller;
    private readonly string _path;
    private readonly Stack<(BitmapSource Image, UIElement[] Marks)> _undo = new();
    private BitmapSource _image = null!;
    private Tool _tool = Tool.Pen;
    private Color _color = Color.FromRgb(0xFF, 0x45, 0x3A);
    private Point _start;
    private Shape? _drawing;
    private Rectangle? _cropRect;
    private bool _dirty;

    public ScreenshotEditor(AppController controller, string path)
    {
        _controller = controller;
        _path = path;
        InitializeComponent();
        Backdrop.FollowTitleBar(this);
        Icon = TrayIconFactory.CreateImageSource();
        SetImage(ImageFiles.Load(path));
        PenTool.IsChecked = true;
        SizeToImage();
        Title = $"WinSpace · {System.IO.Path.GetFileName(path)}";
        PreviewKeyDown += OnKey;
        Closing += (_, e) =>
        {
            if (!_dirty) return;
            var answer = MessageBox.Show(this, "Save your changes to the screenshot?", "WinSpace", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) e.Cancel = true;
            else if (answer == MessageBoxResult.Yes) Save();
        };
    }

    private double Thickness => Math.Max(3, Math.Round(Math.Min(_image.PixelWidth, _image.PixelHeight) / 150.0));

    // ------------------------------------------------------------ image and history

    private void SetImage(BitmapSource image)
    {
        _image = image;
        BaseImage.Source = image;
        Surface.Width = image.PixelWidth;
        Surface.Height = image.PixelHeight;
        SizeText.Text = $"{image.PixelWidth} × {image.PixelHeight}";
    }

    private void SizeToImage()
    {
        var work = SystemParameters.WorkArea;
        // Wide enough for the whole toolbar; no wider than the screen allows.
        MinWidth = Math.Min(MinWidth, work.Width);
        Width = Math.Clamp(_image.PixelWidth + 80, MinWidth, Math.Max(MinWidth, work.Width * 0.9));
        Height = Math.Clamp(_image.PixelHeight + 160, MinHeight, Math.Max(MinHeight, work.Height * 0.9));
    }

    private void PushUndo()
    {
        _undo.Push((_image, Marks.Children.Cast<UIElement>().ToArray()));
        _dirty = true;
    }

    private void Undo()
    {
        if (_undo.Count == 0)
        {
            StatusText.Text = "Nothing to undo";
            return;
        }
        var (image, marks) = _undo.Pop();
        SetImage(image);
        Marks.Children.Clear();
        foreach (var m in marks) Marks.Children.Add(m);
        _dirty = _undo.Count > 0;
        StatusText.Text = "Undone";
    }

    /// <summary>The image with all marks drawn on it, at full resolution.</summary>
    private BitmapSource Render()
    {
        int w = _image.PixelWidth, h = _image.PixelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(_image, new Rect(0, 0, w, h));
            var marks = new VisualBrush(Marks)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, w, h),
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, w, h),
                Stretch = Stretch.None,
            };
            dc.DrawRectangle(marks, null, new Rect(0, 0, w, h));
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    // ------------------------------------------------------------ drawing

    private void Live_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Live.IsMouseCaptured) return; // a right-drag crop is under way
        _start = e.GetPosition(Surface);
        Live.CaptureMouse();
        var brush = new SolidColorBrush(_color);
        brush.Freeze();

        switch (_tool)
        {
            case Tool.Crop:
                StartCrop();
                return;

            case Tool.Pen or Tool.Highlight:
                PushUndo();
                var highlight = _tool == Tool.Highlight;
                var line = new Polyline
                {
                    Stroke = highlight ? new SolidColorBrush(Color.FromArgb(0x70, _color.R, _color.G, _color.B)) : brush,
                    StrokeThickness = highlight ? Thickness * 5 : Thickness,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = highlight ? PenLineCap.Flat : PenLineCap.Round,
                    StrokeEndLineCap = highlight ? PenLineCap.Flat : PenLineCap.Round,
                };
                line.Points.Add(_start);
                line.Points.Add(_start);
                _drawing = line;
                break;

            case Tool.Box:
                PushUndo();
                _drawing = new Rectangle { Stroke = brush, StrokeThickness = Thickness, RadiusX = Thickness, RadiusY = Thickness };
                PlaceRect((Rectangle)_drawing, _start, _start);
                break;

            case Tool.Fill:
                // Solid and fully opaque, so whatever is under it is gone from the saved picture.
                PushUndo();
                _drawing = new Rectangle { Fill = brush, RadiusX = 2, RadiusY = 2 };
                PlaceRect((Rectangle)_drawing, _start, _start);
                break;

            case Tool.Arrow:
                PushUndo();
                _drawing = new Path { Stroke = brush, Fill = brush, StrokeThickness = Thickness, StrokeLineJoin = PenLineJoin.Round, StrokeEndLineCap = PenLineCap.Round, StrokeStartLineCap = PenLineCap.Round };
                break;
        }
        if (_drawing is not null) Marks.Children.Add(_drawing);
    }

    private void StartCrop()
    {
        _cropRect = new Rectangle
        {
            Stroke = Brushes.White,
            StrokeThickness = Math.Max(1.5, Thickness / 2),
            StrokeDashArray = new DoubleCollection { 4, 3 },
            Fill = new SolidColorBrush(Color.FromArgb(0x30, 0x4C, 0xC2, 0xFF)),
        };
        Live.Children.Add(_cropRect);
        PlaceRect(_cropRect, _start, _start);
    }

    /// <summary>Right-drag crops with any tool: no need to switch to Crop and back.</summary>
    private void Live_RightDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (Live.IsMouseCaptured) return; // already drawing with the left button
        _start = e.GetPosition(Surface);
        Live.CaptureMouse();
        StartCrop();
    }

    private void Live_RightUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_cropRect is not null) Live_MouseUp(sender, e);
    }

    private void Live_MouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(Surface);
        if (!Live.IsMouseCaptured)
        {
            StatusText.Text = $"{_tool}  ·  {Math.Clamp((int)p.X, 0, _image.PixelWidth)}, {Math.Clamp((int)p.Y, 0, _image.PixelHeight)}";
            return;
        }

        switch (_drawing)
        {
            case Polyline line:
                line.Points.Add(p);
                break;
            case Rectangle rect:
                PlaceRect(rect, _start, p);
                break;
            case Path arrow:
                arrow.Data = ArrowGeometry(_start, p, Thickness);
                break;
        }
        if (_cropRect is not null)
        {
            PlaceRect(_cropRect, _start, p);
            var r = RectMath.FromDrag(_start.X, _start.Y, p.X, p.Y, _image.PixelWidth, _image.PixelHeight);
            StatusText.Text = $"Crop to {r.Width} × {r.Height}";
        }
    }

    private void Live_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!Live.IsMouseCaptured) return;
        Live.ReleaseMouseCapture();
        var end = e.GetPosition(Surface);
        var tiny = (end - _start).Length < 3;

        if (_cropRect is not null)
        {
            Live.Children.Remove(_cropRect);
            _cropRect = null;
            var r = RectMath.FromDrag(_start.X, _start.Y, end.X, end.Y, _image.PixelWidth, _image.PixelHeight);
            if (r.Width < 4 || r.Height < 4)
            {
                StatusText.Text = "Drag over the part you want to keep";
                return;
            }
            PushUndo();
            var cropped = new CroppedBitmap(Render(), new Int32Rect(r.X, r.Y, r.Width, r.Height));
            cropped.Freeze();
            Marks.Children.Clear();
            SetImage(cropped);
            StatusText.Text = "Cropped · Ctrl+Z to undo";
            return;
        }

        if (_drawing is not null && tiny && _drawing is not Polyline)
        {
            // A click without a drag: drop the empty shape.
            Marks.Children.Remove(_drawing);
            _undo.Pop();
            _dirty = _undo.Count > 0;
        }
        _drawing = null;
    }

    private static void PlaceRect(Rectangle rect, Point a, Point b)
    {
        Canvas.SetLeft(rect, Math.Min(a.X, b.X));
        Canvas.SetTop(rect, Math.Min(a.Y, b.Y));
        rect.Width = Math.Abs(b.X - a.X);
        rect.Height = Math.Abs(b.Y - a.Y);
    }

    private static Geometry ArrowGeometry(Point from, Point to, double thickness)
    {
        var v = to - from;
        var length = v.Length;
        var group = new GeometryGroup();
        if (length < 1) return group;
        v /= length;
        var headLength = Math.Min(length, Math.Max(14, thickness * 5));
        var headWidth = headLength * 0.6;
        var baseCenter = to - v * headLength;
        var normal = new Vector(-v.Y, v.X);

        group.Children.Add(new LineGeometry(from, baseCenter));
        var head = new StreamGeometry();
        using (var ctx = head.Open())
        {
            ctx.BeginFigure(to, isFilled: true, isClosed: true);
            ctx.LineTo(baseCenter + normal * headWidth / 2, true, false);
            ctx.LineTo(baseCenter - normal * headWidth / 2, true, false);
        }
        group.Children.Add(head);
        return group;
    }

    // ------------------------------------------------------------ commands

    private void Copy()
    {
        Clipboard.SetImage(Render());
        StatusText.Text = "Copied to clipboard";
    }

    private void Save()
    {
        try
        {
            var image = Render();
            ImageFiles.SavePng(image, _path);
            Clipboard.SetImage(image);
            _dirty = false;
            _controller.RefreshLastShot();
            Close(); // done: saved and on the clipboard
        }
        catch (IOException ex)
        {
            StatusText.Text = "Could not save: " + ex.Message;
        }
    }

    private void Tool_Checked(object sender, RoutedEventArgs e)
    {
        _tool = sender == CropTool ? Tool.Crop
            : sender == BoxTool ? Tool.Box
            : sender == FillTool ? Tool.Fill
            : sender == ArrowTool ? Tool.Arrow
            : sender == HighlightTool ? Tool.Highlight
            : Tool.Pen;
        if (StatusText is not null)
            StatusText.Text = _tool == Tool.Crop ? "Drag over the part you want to keep" : $"{_tool}: drag on the image · right-drag to crop";
    }

    private void Color_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Background: SolidColorBrush b }) _color = b.Color;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Z when ctrl: Undo(); break;
            case Key.C when ctrl: Copy(); break;
            case Key.S when ctrl: Save(); break;
            case Key.C: CropTool.IsChecked = true; break;
            case Key.P: PenTool.IsChecked = true; break;
            case Key.B: BoxTool.IsChecked = true; break;
            case Key.F: FillTool.IsChecked = true; break;
            case Key.A: ArrowTool.IsChecked = true; break;
            case Key.H: HighlightTool.IsChecked = true; break;
            case Key.Escape: Close(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    private void Copy_Click(object sender, RoutedEventArgs e) => Copy();
    private void Save_Click(object sender, RoutedEventArgs e) => Save();
}
