namespace WinSpace.Core;

/// <summary>
/// Code projects aren't marked by hand: a saved folder that is a git repository (it holds a .git
/// folder, or a .git file for worktrees and submodules) is a project and opens in VS Code.
/// </summary>
public static class Projects
{
    public static bool IsRepo(string folder, Func<string, bool> dirExists, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        try
        {
            var git = System.IO.Path.Combine(LaunchPlanner.Expand(folder.Trim()), ".git");
            return dirExists(git) || fileExists(git);
        }
        catch (ArgumentException)
        {
            return false; // a path Windows can't use
        }
    }

    /// <summary>How a saved item behaves: a folder that is a repository, or has its Code switch on, acts as a project.</summary>
    public static ItemKind Effective(LaunchItem item, Func<string, bool> isRepo) =>
        item.Kind == ItemKind.Folder && (item.Code || isRepo(item.Path)) ? ItemKind.Project : item.Kind;
}
