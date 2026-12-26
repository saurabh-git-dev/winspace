namespace WinSpace.Core;

/// <summary>How to start an item: the values for a ProcessStartInfo.</summary>
public sealed record LaunchPlan(string FileName, string Arguments, bool UseShellExecute, bool Minimized, bool NoWindow);

public static class LaunchPlanner
{
    public static LaunchPlan Plan(LaunchItem item, string? vsCodePath)
    {
        var path = Expand(item.Path);
        return item.Kind switch
        {
            ItemKind.Project when vsCodePath is not null => new LaunchPlan(vsCodePath, Quote(path), false, false, false),
            ItemKind.Project => new LaunchPlan("cmd.exe", "/c code " + Quote(path), false, false, true),
            ItemKind.Folder => new LaunchPlan("explorer.exe", Quote(path), false, false, false),
            ItemKind.App => new LaunchPlan(path, item.Arguments ?? "", true, item.StartMinimized, false),
            _ => new LaunchPlan(path, "", true, false, false),
        };
    }

    /// <summary>Process name to look for when showing the green "running" dot; null for non-apps.</summary>
    public static string? ProcessNameFor(LaunchItem item)
    {
        if (item.Kind != ItemKind.App) return null;
        if (!string.IsNullOrWhiteSpace(item.ProcessName)) return item.ProcessName.Trim();
        var name = Path.GetFileNameWithoutExtension(Expand(item.Path));
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    /// <summary>False only when the item points at an absolute path that does not exist.</summary>
    public static bool Exists(LaunchItem item, Func<string, bool> fileExists, Func<string, bool> dirExists)
    {
        if (item.Kind == ItemKind.Url) return true;
        var path = Expand(item.Path);
        if (!Path.IsPathRooted(path)) return true; // e.g. "wt.exe", resolved through PATH
        return item.Kind == ItemKind.App ? fileExists(path) : dirExists(path);
    }

    public static string? FindVsCode(Func<string, bool> fileExists)
    {
        string[] candidates =
        {
            @"%LOCALAPPDATA%\Programs\Microsoft VS Code\Code.exe",
            @"%ProgramFiles%\Microsoft VS Code\Code.exe",
            @"%ProgramFiles(x86)%\Microsoft VS Code\Code.exe",
        };
        return candidates.Select(Expand).FirstOrDefault(fileExists);
    }

    /// <summary>
    /// Finds a bare exe name ("powershell.exe") on PATH so its real icon can be shown.
    /// Returns the path unchanged if it is already rooted, or null if not found.
    /// </summary>
    public static string? ResolveOnPath(string path, IEnumerable<string> searchDirs, Func<string, bool> fileExists)
    {
        path = Expand(path);
        if (Path.IsPathRooted(path)) return fileExists(path) ? path : null;
        foreach (var dir in searchDirs)
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            string candidate;
            try { candidate = Path.Combine(Expand(dir.Trim().Trim('"')), path); }
            catch (ArgumentException) { continue; }
            if (fileExists(candidate)) return candidate;
        }
        return null;
    }

    public static IEnumerable<string> PathDirectories() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Append(Environment.GetFolderPath(Environment.SpecialFolder.System))
        .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps"));

    public static string Expand(string path) => Environment.ExpandEnvironmentVariables(path ?? "").Trim();

    /// <summary>Quotes a path for a command line; a trailing backslash is doubled so it does not escape the quote.</summary>
    public static string Quote(string path) => path.EndsWith('\\') ? $"\"{path}\\\"" : $"\"{path}\"";
}
