using System.IO;
using System.Windows.Media;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// The icon for code projects: VS Code's own app icon, read once from the installed Code.exe.
/// Null when VS Code isn't installed in a known place; callers then show the code glyph.
/// </summary>
internal static class CodeIcon
{
    private static ImageSource? _icon;
    private static string? _loadedFor;

    public static ImageSource? Get()
    {
        var exe = LaunchPlanner.FindVsCode(File.Exists);
        if (exe is null) return null;
        if (_loadedFor != exe || _icon is null)
        {
            _loadedFor = exe;
            _icon = ShellIcon.For(exe, isFile: true);
        }
        return _icon;
    }
}
