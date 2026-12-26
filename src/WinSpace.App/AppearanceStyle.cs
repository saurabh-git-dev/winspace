using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinSpace.Core;

namespace WinSpace;

/// <summary>Applies the Appearance settings (size, see-through, corners) to the quick bar's or panel's card.</summary>
internal static class AppearanceStyle
{
    public static void Apply(Border root, int scalePercent, AppearanceConfig a)
    {
        var s = scalePercent / 100.0;
        root.LayoutTransform = scalePercent == 100 ? Transform.Identity : new ScaleTransform(s, s);
        root.CornerRadius = new CornerRadius(a.CornerRadius);
        var surface = (SolidColorBrush)Application.Current.FindResource("SurfaceBrush");
        var c = surface.Color;
        var bg = new SolidColorBrush(Color.FromArgb((byte)(c.A * a.Opacity / 100), c.R, c.G, c.B));
        bg.Freeze();
        root.Background = bg;
    }
}
