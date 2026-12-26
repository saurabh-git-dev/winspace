using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class MenuPlacementTests
{
    [Fact]
    public void Opens_below_when_it_fits()
    {
        var (above, max) = MenuPlacement.Decide(spaceAbove: 900, spaceBelow: 600);
        Assert.False(above);
        Assert.Equal(MenuPlacement.Preferred, max);
    }

    [Fact]
    public void Opens_above_when_the_bar_is_near_the_bottom()
    {
        var (above, max) = MenuPlacement.Decide(spaceAbove: 800, spaceBelow: 120);
        Assert.True(above);
        Assert.Equal(MenuPlacement.Preferred, max);
    }

    [Fact]
    public void Tight_both_ways_uses_the_roomier_side_and_caps_to_it()
    {
        var (above, max) = MenuPlacement.Decide(spaceAbove: 250, spaceBelow: 200);
        Assert.True(above);
        Assert.Equal(250, max);
    }

    [Fact]
    public void Prefers_below_when_equal()
    {
        Assert.False(MenuPlacement.Decide(300, 300).Above);
    }

    [Fact]
    public void Never_squeezed_below_the_minimum()
    {
        Assert.Equal(MenuPlacement.Minimum, MenuPlacement.Decide(50, 40).MaxHeight);
    }
}
