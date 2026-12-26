using System.IO;
using System.Windows.Media.Imaging;

namespace WinSpace;

internal static class ImageFiles
{
    /// <summary>Loads an image fully into memory so the file is not locked (it may be overwritten or deleted).</summary>
    public static BitmapSource Load(string path, int decodeWidth = 0)
    {
        var bytes = File.ReadAllBytes(path);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad; // reading from bytes already avoids the URI image cache
        image.StreamSource = new MemoryStream(bytes);
        if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static (int Width, int Height) Size(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        return (frame.PixelWidth, frame.PixelHeight);
    }

    public static void SavePng(BitmapSource image, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
            encoder.Save(stream);
        File.Move(temp, path, overwrite: true);
    }
}
