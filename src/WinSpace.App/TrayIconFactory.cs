using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace WinSpace;

/// <summary>
/// Draws the WinSpace icon so no .ico file is needed: a dark rounded tile with a cyan-to-violet
/// ring, three cyan blocks and one green "live" dot (the running-app dot).
/// </summary>
internal static class TrayIconFactory
{
    public static Icon Create(int size = 32)
    {
        using var bmp = Draw(size);
        var handle = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(handle).Clone();
        Native.DestroyIcon(handle);
        return icon;
    }

    /// <summary>The same icon for WPF windows (title bar, Alt+Tab).</summary>
    public static BitmapSource CreateImageSource(int size = 64)
    {
        using var bmp = Draw(size);
        var hBitmap = bmp.GetHbitmap(Color.FromArgb(0, 0, 0, 0));
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            Native.DeleteObject(hBitmap);
        }
    }

    public static Bitmap Draw(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        float s = size / 32f; // design grid is 32x32
        var outer = new RectangleF(0.5f * s, 0.5f * s, 31f * s, 31f * s);

        // Gradient ring.
        using (var ring = new LinearGradientBrush(outer, Color.FromArgb(0x4C, 0xC2, 0xFF), Color.FromArgb(0xA7, 0x7B, 0xFF), 45f))
        using (var path = RoundedRect(outer, 9 * s))
            g.FillPath(ring, path);

        // Dark tile.
        var inner = RectangleF.Inflate(outer, -2.2f * s, -2.2f * s);
        using (var tile = new SolidBrush(Color.FromArgb(0x16, 0x18, 0x20)))
        using (var path = RoundedRect(inner, 7 * s))
            g.FillPath(tile, path);

        // Three blocks and a live dot.
        var cell = 7.2f * s;
        var gap = 2.4f * s;
        var start = (size - (cell * 2 + gap)) / 2f;
        using var block = new SolidBrush(Color.FromArgb(0x4C, 0xC2, 0xFF));
        using var dim = new SolidBrush(Color.FromArgb(0x9A, 0xA8, 0xFF));
        foreach (var (col, row, brush) in new[] { (0, 0, block), (0, 1, dim), (1, 1, block) })
        {
            using var p = RoundedRect(new RectangleF(start + col * (cell + gap), start + row * (cell + gap), cell, cell), 2.2f * s);
            g.FillPath(brush, p);
        }
        using (var live = new SolidBrush(Color.FromArgb(0x3D, 0xDC, 0x84)))
            g.FillEllipse(live, start + cell + gap + 0.4f * s, start + 0.4f * s, cell - 0.8f * s, cell - 0.8f * s);

        return bmp;
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
