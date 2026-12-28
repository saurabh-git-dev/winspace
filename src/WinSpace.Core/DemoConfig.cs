namespace WinSpace.Core;

/// <summary>
/// Made-up settings for the pictures in docs/ (WinSpace.exe --snapshot): example projects, folders and links,
/// so screenshots never show anyone's real folders, projects, branches or user name.
/// </summary>
public static class DemoConfig
{
    public const string Home = @"C:\Users\you";

    public static AppConfig Create()
    {
        var c = new AppConfig
        {
            Clocks =
            {
                new ClockConfig { Label = "San Francisco", TimeZoneId = "America/Los_Angeles" },
                new ClockConfig { Label = "London", TimeZoneId = "Europe/London" },
                new ClockConfig { Label = "Tokyo", TimeZoneId = "Asia/Tokyo" },
            },
        };
        c.Items.AddRange(new[]
        {
            Project("acme-web", @"C:\code\acme-web", quickBar: true),
            Project("mobile-app", @"C:\code\mobile-app"),
            Project("api-server", @"C:\code\api-server"),
            Project("design-system", @"C:\code\design-system"),
            Project("notes", @"C:\code\notes"),
            new LaunchItem { Name = "Downloads", Kind = ItemKind.Folder, Path = Home + @"\Downloads", OnQuickBar = true },
            new LaunchItem { Name = "Documents", Kind = ItemKind.Folder, Path = Home + @"\Documents" },
            new LaunchItem { Name = "Desktop", Kind = ItemKind.Folder, Path = Home + @"\Desktop" },
            new LaunchItem { Name = "Reports", Kind = ItemKind.Folder, Path = Home + @"\Documents\Reports" },
            new LaunchItem { Name = "Docs", Kind = ItemKind.Url, Path = "https://example.com/docs" },
            new LaunchItem { Name = "Dashboard", Kind = ItemKind.Url, Path = "https://example.com/dashboard" },
        });
        // The usual apps and terminals, from the first-run settings (names only, no personal paths).
        c.Items.AddRange(DefaultConfig.Create(Array.Empty<string>()).Items.Where(i => i.Kind == ItemKind.App));
        return c.Normalize();
    }

    /// <summary>Git marks for the demo projects: a mix of clean, changed and long branch names.</summary>
    public static GitStatus? Git(string name) => name switch
    {
        "acme-web" => new GitStatus(4, 1, 0, 0, "main"),
        "mobile-app" => new GitStatus(12, 3, 0, 0, "feature/onboarding"),
        "api-server" => new GitStatus(0, 0, 0, 0, "main"),
        "design-system" => new GitStatus(0, 0, 2, 0, "develop"),
        _ => null,
    };

    /// <summary>Apps and recent files for the search picture (instead of this PC's Start menu and recent files).</summary>
    public static IReadOnlyList<SearchItem> SearchApps() => new[]
    {
        new SearchItem(SearchKind.App, "Remote Desktop Connection", "mstsc", SearchSource.Apps),
        new SearchItem(SearchKind.App, "Registry Editor", "regedit", SearchSource.Apps),
        new SearchItem(SearchKind.App, "Resource Monitor", "resmon", SearchSource.Apps),
        new SearchItem(SearchKind.App, "Notepad", "notepad", SearchSource.Apps),
    };

    public static IReadOnlyList<SearchItem> SearchRecent() => new[]
    {
        new SearchItem(SearchKind.File, "report-q3.pdf", Home + @"\Documents\Reports\report-q3.pdf", SearchSource.Recent),
        new SearchItem(SearchKind.File, "repo-notes.md", @"C:\code\notes\repo-notes.md", SearchSource.Recent),
    };

    private static LaunchItem Project(string name, string path, bool quickBar = false) =>
        new() { Name = name, Kind = ItemKind.Folder, Path = path, OnQuickBar = quickBar };

    /// <summary>The made-up folders that act as git repositories in the pictures.</summary>
    public static bool IsRepo(string path) => path.StartsWith(@"C:\code\", StringComparison.OrdinalIgnoreCase) && path.Count(c => c == '\\') == 2;
}
