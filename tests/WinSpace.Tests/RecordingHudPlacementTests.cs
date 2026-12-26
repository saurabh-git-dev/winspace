using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class RecordingHudPlacementTests
{
    private static readonly PixelRect Screen = new(0, 0, 1920, 1080);
    private static readonly (int, int) Row = (300, 44);
    private static readonly (int, int) Column = (52, 260);

    [Fact]
    public void Row_above_the_area_when_there_is_room()
    {
        var spot = RecordingMath.PlaceHud(new PixelRect(400, 300, 800, 400), Screen, Row, Column);
        Assert.Equal(new HudSpot(650, 300 - 8 - 44, false, HudEdge.Top), spot);
    }

    [Fact]
    public void Row_below_when_the_area_touches_the_top()
    {
        var spot = RecordingMath.PlaceHud(new PixelRect(400, 0, 800, 400), Screen, Row, Column);
        Assert.Equal(HudEdge.Bottom, spot.Edge);
        Assert.Equal(408, spot.Y);
        Assert.False(spot.Vertical);
    }

    [Fact]
    public void Column_beside_when_the_area_is_full_height()
    {
        var spot = RecordingMath.PlaceHud(new PixelRect(100, 0, 1000, 1080), Screen, Row, Column);
        Assert.Equal(new HudSpot(1108, 540 - 130, true, HudEdge.Right), spot);
        var left = RecordingMath.PlaceHud(new PixelRect(900, 0, 1020, 1080), Screen, Row, Column);
        Assert.Equal(HudEdge.Left, left.Edge);
        Assert.Equal(900 - 8 - 52, left.X);
    }

    [Fact]
    public void Inside_the_top_for_the_whole_screen()
    {
        var spot = RecordingMath.PlaceHud(Screen, Screen, Row, Column);
        Assert.Equal(new HudSpot(810, 8, false, HudEdge.Inside), spot);
    }

    [Fact]
    public void Follows_the_mouse_along_the_chosen_side_and_stays_on_screen()
    {
        var area = new PixelRect(400, 300, 800, 400);
        Assert.Equal(new HudSpot(400 + 800 + 8, 500 - 130, true, HudEdge.Right),
            RecordingMath.PlaceHud(area, Screen, Row, Column, HudEdge.Right, 500));
        var bottom = RecordingMath.PlaceHud(area, Screen, Row, Column, HudEdge.Bottom, 1900);
        Assert.Equal(1920 - 300, bottom.X); // clamped to the screen
        Assert.Equal(708, bottom.Y);
    }

    [Fact]
    public void Chosen_side_with_no_room_goes_inside_that_side()
    {
        var spot = RecordingMath.PlaceHud(new PixelRect(0, 0, 800, 400), Screen, Row, Column, HudEdge.Top, 300);
        Assert.Equal(new HudSpot(150, 8, false, HudEdge.Inside), spot);
    }

    [Theory]
    [InlineData(600, 302, HudEdge.Top, 600)]
    [InlineData(600, 695, HudEdge.Bottom, 600)]
    [InlineData(395, 450, HudEdge.Left, 450)]
    [InlineData(1206, 450, HudEdge.Right, 450)]
    public void Mouse_on_the_outline_picks_that_side(int x, int y, HudEdge edge, int along)
    {
        Assert.Equal((edge, along), RecordingMath.EdgeUnder(new PixelRect(400, 300, 800, 400), x, y));
    }

    [Theory]
    [InlineData(600, 500)] // well inside
    [InlineData(600, 250)] // well outside
    [InlineData(100, 302)] // level with the top edge but far to the left
    public void Mouse_away_from_the_outline_picks_nothing(int x, int y)
    {
        Assert.Null(RecordingMath.EdgeUnder(new PixelRect(400, 300, 800, 400), x, y));
    }
}
