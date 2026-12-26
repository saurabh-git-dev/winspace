using System.Linq;
using WinSpace.Core;

namespace WinSpace;

/// <summary>Puts a saved window position back on a monitor that's actually there.</summary>
internal static class WindowPlacement
{
    public static (int X, int Y) Fit(ScreenPoint saved, int width, int height)
    {
        var areas = System.Windows.Forms.Screen.AllScreens
            .Select(s => (s.WorkingArea.Left, s.WorkingArea.Top, s.WorkingArea.Right, s.WorkingArea.Bottom))
            .ToList();
        var p = Placement.Fit(saved, width, height, areas);
        return (p.X, p.Y);
    }
}
