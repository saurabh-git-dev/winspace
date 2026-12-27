using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class AppearanceTests
{
    private static readonly PixelRect Work = new(2560, 0, 2560, 1392); // second display, taskbar below

    [Fact]
    public void Defaults_keep_todays_look()
    {
        var a = new AppConfig().Normalize().Appearance;
        Assert.Equal(QuickBarSpot.Free, a.QuickBarSpot);
        Assert.True(a.QuickBarDraggable);
        Assert.Equal(288, a.MenuHeight);
        Assert.Equal(640, a.PanelWidth);
        Assert.Equal(100, a.QuickBarScale);
        Assert.Equal(100, a.PanelScale);
        Assert.Equal(100, a.Opacity);
        Assert.Equal(8, a.CornerRadius);
        Assert.Equal(ColorMode.Auto, a.PanelTheme);
        Assert.Equal(ColorMode.Dark, a.QuickBarTheme);
        Assert.True(a.Transparency);
    }

    [Fact]
    public void Hand_edited_values_are_kept_in_range()
    {
        var a = new AppearanceConfig { QuickBarScale = 400, PanelScale = 10, MenuHeight = 5, PanelWidth = 99999, Opacity = 3, CornerRadius = -4, QuickBarSpot = (QuickBarSpot)42 }.Normalize();
        Assert.Equal(150, a.QuickBarScale);
        Assert.Equal(75, a.PanelScale);
        Assert.Equal(160, a.MenuHeight);
        Assert.Equal(1200, a.PanelWidth);
        Assert.Equal(60, a.Opacity);
        Assert.Equal(0, a.CornerRadius);
        Assert.Equal(QuickBarSpot.Free, a.QuickBarSpot);
    }

    [Fact]
    public void Missing_section_in_an_old_settings_file_gets_defaults()
    {
        var c = new AppConfig { Appearance = null! }.Normalize();
        Assert.Equal(640, c.Appearance.PanelWidth);
    }

    [Fact]
    public void Center_spots_on_the_display_under_the_mouse()
    {
        Assert.Equal((2560 + 1080, 646), QuickBarPlacement.Place(QuickBarSpot.Center, Work, 3000, 500, 400, 100));
        Assert.Equal((2560 + 1080, 24), QuickBarPlacement.Place(QuickBarSpot.TopCenter, Work, 3000, 500, 400, 100));
        Assert.Equal((2560 + 1080, 1392 - 100 - 24), QuickBarPlacement.Place(QuickBarSpot.BottomCenter, Work, 3000, 500, 400, 100));
    }

    [Fact]
    public void Free_opens_above_the_mouse_or_below_near_the_top()
    {
        Assert.Equal((2800, 396), QuickBarPlacement.Place(QuickBarSpot.Free, Work, 3000, 500, 400, 100));
        Assert.Equal((2800, 62), QuickBarPlacement.Place(QuickBarSpot.Free, Work, 3000, 50, 400, 100));
        Assert.Equal((2560, 396), QuickBarPlacement.Place(QuickBarSpot.Free, Work, 2570, 500, 400, 100)); // kept on screen
    }

    [Fact]
    public void Free_uses_the_saved_spot_but_centred_spots_ignore_it()
    {
        Assert.Equal((100, 200), QuickBarPlacement.Place(QuickBarSpot.Free, Work, 3000, 500, 400, 100, (100, 200)));
        Assert.Equal((2560 + 1080, 24), QuickBarPlacement.Place(QuickBarSpot.TopCenter, Work, 3000, 500, 400, 100, (100, 200)));
    }

    [Fact]
    public void Appearance_round_trips_through_settings_json()
    {
        var c = new AppConfig();
        c.Appearance.QuickBarSpot = QuickBarSpot.BottomCenter;
        c.Appearance.PanelWidth = 720;
        var back = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(System.Text.Json.JsonSerializer.Serialize(c, ConfigStore.Options), ConfigStore.Options)!.Normalize();
        Assert.Equal(QuickBarSpot.BottomCenter, back.Appearance.QuickBarSpot);
        Assert.Equal(720, back.Appearance.PanelWidth);
    }

    [Theory]
    [InlineData(ColorMode.Auto, true, true)]
    [InlineData(ColorMode.Auto, false, false)]
    [InlineData(ColorMode.Light, true, false)]
    [InlineData(ColorMode.Dark, false, true)]
    public void Theme_follows_windows_or_the_choice(ColorMode mode, bool windowsDark, bool expected)
    {
        Assert.Equal(expected, AppearanceConfig.IsDark(mode, windowsDark));
    }

    [Theory]
    [InlineData(0, WindowCorners.Square)]
    [InlineData(4, WindowCorners.Small)]
    [InlineData(8, WindowCorners.Round)]
    [InlineData(16, WindowCorners.Round)]
    public void Corner_setting_maps_to_windows_corner_styles(int radius, WindowCorners expected)
    {
        Assert.Equal(expected, new AppearanceConfig { CornerRadius = radius }.Normalize().CornerStyle());
    }

    [Fact]
    public void Theme_and_transparency_are_saved_and_bad_values_reset()
    {
        var c = new AppConfig { Appearance = new AppearanceConfig { PanelTheme = ColorMode.Dark, QuickBarTheme = ColorMode.Light, Transparency = false } };
        var json = System.Text.Json.JsonSerializer.Serialize(c, ConfigStore.Options);
        Assert.DoesNotContain("cornerStyle", json, StringComparison.OrdinalIgnoreCase);
        var back = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json, ConfigStore.Options)!.Normalize();
        Assert.Equal(ColorMode.Dark, back.Appearance.PanelTheme);
        Assert.Equal(ColorMode.Light, back.Appearance.QuickBarTheme);
        Assert.False(back.Appearance.Transparency);
        var bad = new AppearanceConfig { PanelTheme = (ColorMode)9, QuickBarTheme = (ColorMode)9 }.Normalize();
        Assert.Equal(ColorMode.Auto, bad.PanelTheme);
        Assert.Equal(ColorMode.Dark, bad.QuickBarTheme);
    }
}
