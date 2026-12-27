using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinSpace.Core;

namespace WinSpace;

/// <summary>Applies the Appearance settings to the quick bar or panel: size here, corners and material in <see cref="Backdrop"/>.</summary>
internal static class AppearanceStyle
{
    public static void Apply(Window window, Border root, int scalePercent, AppearanceConfig a, BackdropKind kind)
    {
        var s = scalePercent / 100.0;
        root.LayoutTransform = scalePercent == 100 ? Transform.Identity : new ScaleTransform(s, s);
        Backdrop.ApplyTo(window, kind, a);
    }
}
