using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinSpace;

/// <summary>
/// The icon Windows shows for anything with a shell name: a file, a folder, or a Start-menu app
/// ("shell:AppsFolder\…", Store apps included). Cached; call on the UI thread.
/// </summary>
internal static class ShellIcon
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx, cy;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bindCtx, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);

    private const int SIIGBF_ICONONLY = 0x04, SIIGBF_BIGGERSIZEOK = 0x01;

    /// <summary>Icon for a shell parsing name; for plain files, one cached per file type (except programs and shortcuts).</summary>
    public static ImageSource? For(string parsingName, bool isFile = false)
    {
        var key = parsingName;
        if (isFile)
        {
            var ext = System.IO.Path.GetExtension(parsingName);
            if (ext.Length > 0 && !ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".ico", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".url", StringComparison.OrdinalIgnoreCase))
                key = "ext:" + ext;
        }
        return Cache.GetOrAdd(key, _ => Load(parsingName));
    }

    /// <summary>
    /// The picture Explorer shows for a file (for a video, a frame from it), about <paramref name="size"/> pixels. Not cached.
    /// </summary>
    public static ImageSource? Thumbnail(string path, int size) => Load(path, size, SIIGBF_THUMBNAILONLY | SIIGBF_BIGGERSIZEOK);

    private const int SIIGBF_THUMBNAILONLY = 0x08;

    private static ImageSource? Load(string parsingName) => Load(parsingName, 32, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK);

    private static ImageSource? Load(string parsingName, int size, int flags)
    {
        try
        {
            SHCreateItemFromParsingName(parsingName, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
            var hr = factory.GetImage(new SIZE { cx = size, cy = size }, flags, out var hbitmap);
            Marshal.ReleaseComObject(factory);
            if (hr != 0 || hbitmap == IntPtr.Zero) return null;
            try
            {
                var source = Imaging.CreateBitmapSourceFromHBitmap(hbitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                // The bitmap comes with premultiplied alpha that WPF reads as plain BGR: convert so edges aren't black.
                var fixedSource = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
                fixedSource.Freeze();
                return fixedSource;
            }
            finally
            {
                DeleteObject(hbitmap);
            }
        }
        catch (Exception)
        {
            return null; // no icon: the tile shows its glyph instead
        }
    }
}
