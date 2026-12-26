using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class FavoritesTests
{
    private const string Repo = @"E:\Work\repo";

    [Fact]
    public void Desktop_app_is_saved_by_its_exe_and_removed_on_second_click()
    {
        var c = new AppConfig();
        const string slack = @"C:\Users\me\AppData\Local\slack\slack.exe";
        Assert.Equal(FavoriteState.None, Favorites.AppStateOf(c, slack));
        Assert.Equal(FavoriteState.App, Favorites.ToggleApp(c, slack, "Slack"));
        var item = c.Items.Single();
        Assert.Equal(ItemKind.App, item.Kind);
        Assert.Equal(slack, item.Path);
        Assert.Equal("slack", item.ProcessName);
        Assert.False(item.StartMinimized);
        Assert.Equal(FavoriteState.App, Favorites.AppStateOf(c, slack));
        Assert.Equal(FavoriteState.None, Favorites.ToggleApp(c, slack, "Slack"));
        Assert.Empty(c.Items);
    }

    [Theory]
    [InlineData("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", @"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App")]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Docker\Docker Desktop.exe", @"shell:AppsFolder\{6D809377-6AF0-444B-8957-A3773F02200E}\Docker\Docker Desktop.exe")]
    [InlineData(@"C:\Tools\app.exe", @"C:\Tools\app.exe")]
    [InlineData(@"%ProgramFiles%\Docker\Docker Desktop.exe", @"%ProgramFiles%\Docker\Docker Desktop.exe")]
    [InlineData(@"shell:AppsFolder\x!App", @"shell:AppsFolder\x!App")]
    public void Store_and_known_folder_apps_launch_through_the_start_menu(string id, string path) =>
        Assert.Equal(path, Favorites.AppPath(id));

    [Fact]
    public void Store_app_has_no_process_to_watch_and_already_saved_apps_show_starred()
    {
        var c = new AppConfig();
        Favorites.ToggleApp(c, "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "Terminal");
        Assert.Null(c.Items.Single().ProcessName);
        // An app saved earlier by hand (in settings) is found by its own path.
        c.Items.Add(new LaunchItem { Name = "Docker", Kind = ItemKind.App, Path = @"%ProgramFiles%\Docker\Docker Desktop.exe" });
        Assert.Equal(FavoriteState.App, Favorites.AppStateOf(c, @"%ProgramFiles%\Docker\Docker Desktop.exe"));
        // Folders with the same path aren't apps.
        c.Items.Add(new LaunchItem { Name = "Tools", Kind = ItemKind.Folder, Path = @"C:\Tools\app.exe" });
        Assert.Equal(FavoriteState.None, Favorites.AppStateOf(c, @"C:\Tools\app.exe"));
    }

    [Fact]
    public void Each_click_moves_one_step_and_back_to_none()
    {
        var c = new AppConfig();
        Assert.Equal(FavoriteState.Folder, Favorites.Cycle(c, Repo, "repo"));
        Assert.Equal(ItemKind.Folder, c.Items.Single().Kind);
        Assert.Equal("repo", c.Items.Single().Name);

        Assert.Equal(FavoriteState.Project, Favorites.Cycle(c, Repo, "repo"));
        Assert.Equal(ItemKind.Project, c.Items.Single().Kind);

        Assert.Equal(FavoriteState.None, Favorites.Cycle(c, Repo, "repo"));
        Assert.Empty(c.Items);
    }

    [Fact]
    public void Matches_saved_paths_ignoring_case_and_trailing_slash()
    {
        var c = new AppConfig();
        c.Items.Add(new LaunchItem { Name = "Repo", Kind = ItemKind.Project, Path = @"e:\work\REPO\" });
        Assert.Equal(FavoriteState.Project, Favorites.StateOf(c, Repo));
        Assert.Equal(FavoriteState.None, Favorites.Cycle(c, Repo, "repo"));
        Assert.Empty(c.Items);
    }

    [Fact]
    public void Leaves_other_items_alone()
    {
        var c = new AppConfig();
        c.Items.Add(new LaunchItem { Name = "Slack", Kind = ItemKind.App, Path = @"C:\slack.exe" });
        c.Items.Add(new LaunchItem { Name = "Docs", Kind = ItemKind.Folder, Path = @"C:\Docs" });
        Favorites.Cycle(c, Repo, "");
        Assert.Equal(3, c.Items.Count);
        Assert.Equal("repo", c.Items.Last().Name); // name from the folder when none given
    }
}
