namespace WinSpace.Core;

/// <summary>Where a folder stands in your saved list: not saved, a saved folder, or a code project.</summary>
public enum FavoriteState
{
    None,
    Folder,
    Project,
    /// <summary>An app saved to your apps (apps only have saved / not saved).</summary>
    App,
}

/// <summary>
/// The star on search results. Each click moves a folder one step: not saved → saved folder →
/// code project (opens in VS Code) → not saved.
/// </summary>
public static class Favorites
{
    public static FavoriteState StateOf(AppConfig config, string path)
    {
        var item = Find(config, path);
        return item?.Kind switch
        {
            ItemKind.Project => FavoriteState.Project,
            ItemKind.Folder => FavoriteState.Folder,
            _ => FavoriteState.None,
        };
    }

    public static FavoriteState Next(FavoriteState state) => state switch
    {
        FavoriteState.None => FavoriteState.Folder,
        FavoriteState.Folder => FavoriteState.Project,
        _ => FavoriteState.None,
    };

    /// <summary>Moves <paramref name="path"/> to its next state in <paramref name="config"/> and returns the new state.</summary>
    public static FavoriteState Cycle(AppConfig config, string path, string name)
    {
        var next = Next(StateOf(config, path));
        var item = Find(config, path);
        switch (next)
        {
            case FavoriteState.Folder:
                config.Items.Add(new LaunchItem { Name = Clean(name, path), Kind = ItemKind.Folder, Path = path });
                break;
            case FavoriteState.Project:
                item!.Kind = ItemKind.Project;
                break;
            default:
                if (item is not null) config.Items.Remove(item);
                break;
        }
        return next;
    }

    // ---- apps: the star saves a Start-menu app to your apps, a second click removes it.

    /// <summary>
    /// What a saved app should launch for a Start-menu app id: the exe itself for desktop apps
    /// ("C:\…\slack.exe"), otherwise the Start-menu entry ("shell:AppsFolder\…" for store apps and the like).
    /// </summary>
    public static string AppPath(string appId) =>
        appId.StartsWith(@"shell:", StringComparison.OrdinalIgnoreCase) ||
        // Ids like "{known-folder GUID}\app.exe" only work through the Start menu.
        appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !appId.StartsWith('{')
            ? appId
            : @"shell:AppsFolder\" + appId;

    public static FavoriteState AppStateOf(AppConfig config, string appId) =>
        FindApp(config, appId) is null ? FavoriteState.None : FavoriteState.App;

    /// <summary>Saves the app if it isn't saved, removes it if it is. Returns the new state.</summary>
    public static FavoriteState ToggleApp(AppConfig config, string appId, string name)
    {
        if (FindApp(config, appId) is { } saved)
        {
            config.Items.Remove(saved);
            return FavoriteState.None;
        }
        var path = AppPath(appId);
        config.Items.Add(new LaunchItem
        {
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(appId) : name.Trim(),
            Kind = ItemKind.App,
            Path = path,
            // Desktop apps: the green dot follows the exe; Start-menu entries have no process name to watch.
            ProcessName = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(path) : null,
            StartMinimized = false,
        });
        return FavoriteState.App;
    }

    private static LaunchItem? FindApp(AppConfig config, string appId)
    {
        var path = AppPath(appId);
        return config.Items.FirstOrDefault(i => i.Kind == ItemKind.App && (Same(i.Path, path) || Same(i.Path, appId)));
    }

    private static LaunchItem? Find(AppConfig config, string path) =>
        config.Items.FirstOrDefault(i => i.Kind is ItemKind.Folder or ItemKind.Project && Same(i.Path, path));

    private static bool Same(string a, string b) =>
        string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static string Clean(string name, string path) =>
        string.IsNullOrWhiteSpace(name) ? Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path : name;
}
