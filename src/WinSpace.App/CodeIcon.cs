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

    /// <summary>Snapshot mode with made-up folders: those count as repositories by their path.</summary>
    public static bool Demo { get; set; }

    /// <summary>Whether a saved folder is a git repository, so it opens as code.</summary>
    public static bool IsRepo(string path) => Demo ? DemoConfig.IsRepo(path) : Projects.IsRepo(path, Directory.Exists, File.Exists);

    /// <summary>A saved item as it behaves: folders that are repositories (or have Code on) are projects.</summary>
    public static ItemKind KindOf(LaunchItem item) => Projects.Effective(item, IsRepo);
}
