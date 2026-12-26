using WinSpace.Core;

namespace WinSpace.Tests;

public class LaunchPlannerTests
{
    [Fact]
    public void Project_opens_in_vscode_when_found()
    {
        var plan = LaunchPlanner.Plan(new LaunchItem { Kind = ItemKind.Project, Path = @"E:\code\my app" }, @"C:\VS\Code.exe");
        Assert.Equal(@"C:\VS\Code.exe", plan.FileName);
        Assert.Equal("\"E:\\code\\my app\"", plan.Arguments);
        Assert.False(plan.UseShellExecute);
    }

    [Fact]
    public void Project_falls_back_to_code_command_without_window()
    {
        var plan = LaunchPlanner.Plan(new LaunchItem { Kind = ItemKind.Project, Path = @"E:\code\app" }, null);
        Assert.Equal("cmd.exe", plan.FileName);
        Assert.Equal("/c code \"E:\\code\\app\"", plan.Arguments);
        Assert.True(plan.NoWindow);
    }

    [Fact]
    public void Folder_opens_in_explorer_with_safe_trailing_backslash()
    {
        var plan = LaunchPlanner.Plan(new LaunchItem { Kind = ItemKind.Folder, Path = @"C:\" }, null);
        Assert.Equal("explorer.exe", plan.FileName);
        Assert.Equal("\"C:\\\\\"", plan.Arguments);
    }

    [Fact]
    public void App_expands_environment_variables_and_starts_minimised()
    {
        var plan = LaunchPlanner.Plan(new LaunchItem { Kind = ItemKind.App, Path = @"%WINDIR%\notepad.exe", Arguments = "-x" }, null);
        Assert.Equal(Path.Combine(Environment.GetEnvironmentVariable("WINDIR")!, "notepad.exe"), plan.FileName);
        Assert.Equal("-x", plan.Arguments);
        Assert.True(plan.Minimized);
        Assert.True(plan.UseShellExecute);
    }

    [Fact]
    public void Process_name_defaults_to_exe_name()
    {
        Assert.Equal("slack", LaunchPlanner.ProcessNameFor(new LaunchItem { Kind = ItemKind.App, Path = @"C:\x\slack.exe" }));
        Assert.Equal("Docker Desktop", LaunchPlanner.ProcessNameFor(new LaunchItem { Kind = ItemKind.App, Path = "d.exe", ProcessName = " Docker Desktop " }));
        Assert.Null(LaunchPlanner.ProcessNameFor(new LaunchItem { Kind = ItemKind.Folder, Path = @"C:\x" }));
    }

    [Fact]
    public void Exists_checks_only_rooted_paths()
    {
        Func<string, bool> none = _ => false;
        Assert.True(LaunchPlanner.Exists(new LaunchItem { Kind = ItemKind.App, Path = "wt.exe" }, none, none));
        Assert.False(LaunchPlanner.Exists(new LaunchItem { Kind = ItemKind.App, Path = @"C:\missing.exe" }, none, none));
        Assert.True(LaunchPlanner.Exists(new LaunchItem { Kind = ItemKind.Folder, Path = @"C:\dir" }, none, _ => true));
        Assert.True(LaunchPlanner.Exists(new LaunchItem { Kind = ItemKind.Url, Path = "https://example.com" }, none, none));
    }

    [Fact]
    public void Finds_vscode_in_user_install_first()
    {
        var expected = Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Programs\Microsoft VS Code\Code.exe");
        Assert.Equal(expected, LaunchPlanner.FindVsCode(p => true));
        Assert.Null(LaunchPlanner.FindVsCode(p => false));
    }
}
