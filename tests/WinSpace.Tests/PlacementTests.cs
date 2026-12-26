using System.Collections.Generic;
using System.Text.Json;
using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class PlacementTests
{
    private static readonly List<(int L, int T, int R, int B)> TwoScreens = new()
    {
        (0, 0, 1920, 1040),
        (1920, 0, 3840, 1040),
    };

    [Fact]
    public void Position_on_a_screen_is_kept()
    {
        Assert.Equal(new ScreenPoint(100, 200), Placement.Fit(new ScreenPoint(100, 200), 400, 60, TwoScreens));
        Assert.Equal(new ScreenPoint(2500, 300), Placement.Fit(new ScreenPoint(2500, 300), 400, 60, TwoScreens));
    }

    [Fact]
    public void Window_hanging_off_the_edge_is_pulled_in()
    {
        Assert.Equal(new ScreenPoint(1520, 980), Placement.Fit(new ScreenPoint(1800, 1020), 400, 60, TwoScreens.GetRange(0, 1)));
    }

    [Fact]
    public void Position_on_an_unplugged_screen_moves_to_the_nearest()
    {
        var oneScreen = TwoScreens.GetRange(0, 1);
        Assert.Equal(new ScreenPoint(1520, 300), Placement.Fit(new ScreenPoint(2500, 300), 400, 60, oneScreen));
        Assert.Equal(new ScreenPoint(0, 0), Placement.Fit(new ScreenPoint(-900, -50), 400, 60, oneScreen));
    }

    [Fact]
    public void No_screens_leaves_it_alone()
    {
        Assert.Equal(new ScreenPoint(5, 5), Placement.Fit(new ScreenPoint(5, 5), 10, 10, new List<(int, int, int, int)>()));
    }

    [Fact]
    public void Window_state_round_trips_through_settings_json()
    {
        var config = new AppConfig();
        config.Windows.QuickBarPinned = true;
        config.Windows.QuickBarAt = new ScreenPoint(10, 20);
        var json = JsonSerializer.Serialize(config, ConfigStore.Options);
        var back = JsonSerializer.Deserialize<AppConfig>(json, ConfigStore.Options)!;
        Assert.True(back.Windows.QuickBarPinned);
        Assert.Equal(new ScreenPoint(10, 20), back.Windows.QuickBarAt);
        Assert.False(back.Windows.PanelPinned);
        Assert.Null(back.Windows.PanelAt);
    }

    [Fact]
    public void Settings_save_keeps_pins_made_while_it_was_open()
    {
        var opened = new AppConfig();
        var edited = new AppConfig();
        var live = new AppConfig();
        live.Windows.PanelPinned = true;
        live.Windows.PanelAt = new ScreenPoint(50, 60);
        ConfigCopy.KeepChangesMadeMeanwhile(edited, opened, live);
        Assert.True(edited.Windows.PanelPinned);
        Assert.Equal(new ScreenPoint(50, 60), edited.Windows.PanelAt);
    }
}
