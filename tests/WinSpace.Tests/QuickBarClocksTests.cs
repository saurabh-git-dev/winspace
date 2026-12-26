using System.Collections.Generic;
using System.Linq;
using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class QuickBarClocksTests
{
    private static bool IsLocal(ClockConfig c) => c.TimeZoneId == "Local";

    private static List<ClockConfig> Three() => new()
    {
        new() { Label = "Local", TimeZoneId = "Local" },
        new() { Label = "UTC", TimeZoneId = "UTC" },
        new() { Label = "London", TimeZoneId = "GMT Standard Time" },
    };

    [Fact]
    public void Nothing_set_shows_first_non_local_clock()
    {
        Assert.Equal(new[] { 1 }, QuickBarClocks.Pick(Three(), IsLocal));
    }

    [Fact]
    public void Only_local_clocks_shows_the_first()
    {
        var clocks = new List<ClockConfig> { new() { TimeZoneId = "Local" } };
        Assert.Equal(new[] { 0 }, QuickBarClocks.Pick(clocks, IsLocal));
        Assert.Empty(QuickBarClocks.Pick(new List<ClockConfig>(), IsLocal));
    }

    [Fact]
    public void Switched_on_clocks_are_shown_in_order()
    {
        var clocks = Three();
        clocks[0].OnQuickBar = true;
        clocks[2].OnQuickBar = true;
        Assert.Equal(new[] { 0, 2 }, QuickBarClocks.Pick(clocks, IsLocal));
    }

    [Fact]
    public void All_switched_off_shows_none()
    {
        var clocks = Three();
        foreach (var c in clocks) c.OnQuickBar = false;
        Assert.Empty(QuickBarClocks.Pick(clocks, IsLocal));
    }

    [Fact]
    public void Set_keeps_what_was_shown_and_changes_only_that_clock()
    {
        var clocks = Three();
        QuickBarClocks.Set(clocks, 2, true, IsLocal);
        Assert.Equal(new[] { 1, 2 }, QuickBarClocks.Pick(clocks, IsLocal));

        QuickBarClocks.Set(clocks, 1, false, IsLocal);
        Assert.Equal(new[] { 2 }, QuickBarClocks.Pick(clocks, IsLocal));
        Assert.All(clocks, c => Assert.True(c.OnQuickBar.HasValue));
    }
}
