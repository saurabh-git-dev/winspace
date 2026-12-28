namespace WinSpace.Core;

public static class DefaultConfig
{
    /// <summary>First-run settings. <paramref name="projects"/> are folders to list as VS Code projects.</summary>
    public static AppConfig Create(IEnumerable<string> projects)
    {
        var config = new AppConfig
        {
            Clocks =
            {
                new ClockConfig { Label = "Local", TimeZoneId = "Local" },
                new ClockConfig { Label = "UTC", TimeZoneId = "UTC" },
                new ClockConfig { Label = "London", TimeZoneId = "Europe/London" },
                new ClockConfig { Label = "New York", TimeZoneId = "America/New_York" },
                new ClockConfig { Label = "Tokyo", TimeZoneId = "Asia/Tokyo" },
            },
        };

        var first = true;
        foreach (var project in projects.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            config.Items.Add(new LaunchItem
            {
                Name = Path.GetFileName(project.TrimEnd('\\', '/')),
                Kind = ItemKind.Folder, // a git repository, so it opens as code
                Path = project,
                OnQuickBar = first,
            });
            first = false;
        }

        config.Items.AddRange(new[]
        {
            new LaunchItem { Name = "Downloads", Kind = ItemKind.Folder, Path = @"%USERPROFILE%\Downloads", OnQuickBar = true },
            new LaunchItem { Name = "Documents", Kind = ItemKind.Folder, Path = @"%USERPROFILE%\Documents" },
            new LaunchItem { Name = "Desktop", Kind = ItemKind.Folder, Path = @"%USERPROFILE%\Desktop" },
            new LaunchItem
            {
                Name = "Docker", Kind = ItemKind.App, OnQuickBar = true,
                Path = @"%ProgramFiles%\Docker\Docker\Docker Desktop.exe", ProcessName = "Docker Desktop",
            },
            new LaunchItem
            {
                Name = "Slack", Kind = ItemKind.App, OnQuickBar = true,
                Path = @"%LOCALAPPDATA%\slack\slack.exe", ProcessName = "slack",
            },
            new LaunchItem
            {
                Name = "KeePassXC", Kind = ItemKind.App, OnQuickBar = true,
                Path = @"%ProgramFiles%\KeePassXC\KeePassXC.exe", ProcessName = "KeePassXC",
            },
        });
        config.Items.AddRange(Terminals());

        return config;
    }

    public const string TerminalsGroup = "Terminals";

    /// <summary>Windows Terminal, PowerShell and Git Bash as one row of icons; each click opens a new window.</summary>
    public static IEnumerable<LaunchItem> Terminals() => new[]
    {
        new LaunchItem
        {
            Name = "Terminal", Kind = ItemKind.App, Path = "wt.exe", ProcessName = "WindowsTerminal",
            StartMinimized = false, NewWindow = true, Group = TerminalsGroup,
        },
        new LaunchItem
        {
            Name = "PowerShell", Kind = ItemKind.App, Path = "powershell.exe", Arguments = "-NoLogo",
            StartMinimized = false, NewWindow = true, Group = TerminalsGroup,
        },
        new LaunchItem
        {
            Name = "Git Bash", Kind = ItemKind.App, Path = @"%ProgramFiles%\Git\git-bash.exe", Arguments = "--cd-to-home",
            StartMinimized = false, NewWindow = true, Group = TerminalsGroup,
        },
    };
}
