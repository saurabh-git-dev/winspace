using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WinSpace;

/// <summary>Renders a window's content to a PNG on a desktop-like background.</summary>
internal static class SnapshotRenderer
{
    public static void Render(FrameworkElement root, double width, string file, bool framed = false)
    {
        root.Measure(new Size(width, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        root.Measure(new Size(width, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();

        const double scale = 1.5;
        var content = root.DesiredSize;
        // Windows draws the frame of the quick bar, panel and settings (corners, border, shadow): draw the same here.
        var pad = framed ? 28.0 : 0;
        var size = new Size(content.Width + pad * 2, content.Height + pad * 2);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            var wallpaper = Theme.IsDark
                ? new LinearGradientBrush(Color.FromRgb(0x2B, 0x3A, 0x4F), Color.FromRgb(0x1A, 0x22, 0x30), 45)
                : new LinearGradientBrush(Color.FromRgb(0xDC, 0xE6, 0xF2), Color.FromRgb(0xB4, 0xC8, 0xE0), 45);
            dc.DrawRectangle(wallpaper, null, new Rect(size));
            var box = new Rect(pad, pad, content.Width, content.Height);
            if (framed)
            {
                for (var i = 1; i <= 8; i++)
                {
                    var shadow = new SolidColorBrush(Color.FromArgb((byte)(Theme.IsDark ? 14 : 8), 0, 0, 0));
                    dc.DrawRoundedRectangle(shadow, null, new Rect(box.X - i, box.Y - i + 4, box.Width + i * 2, box.Height + i * 2), 8 + i, 8 + i);
                }
                dc.PushClip(new RectangleGeometry(box, 8, 8));
            }
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, box);
            if (framed)
            {
                dc.Pop();
                var stroke = new Pen(new SolidColorBrush(Theme.IsDark ? Color.FromArgb(0x40, 0x75, 0x75, 0x75) : Color.FromArgb(0x26, 0, 0, 0)), 1);
                dc.DrawRoundedRectangle(null, stroke, new Rect(box.X + 0.5, box.Y + 0.5, box.Width - 1, box.Height - 1), 8, 8);
            }
        }

        var bmp = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
