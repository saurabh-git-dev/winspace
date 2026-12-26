using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class HotkeyCycleTests
{
    [Fact]
    public void Unpinned_cycle_is_bar_then_panel_then_back()
    {
        Assert.Equal(HotkeyStep.ShowBar, HotkeyCycle.Next(false, false, false, false));
        Assert.Equal(HotkeyStep.ShowPanel, HotkeyCycle.Next(true, false, true, false));
        Assert.Equal(HotkeyStep.PanelBack, HotkeyCycle.Next(false, false, false, true));
    }

    [Fact]
    public void Pinned_bar_sitting_idle_gets_focused_first()
    {
        Assert.Equal(HotkeyStep.ShowBar, HotkeyCycle.Next(true, true, false, false));
    }

    [Fact]
    public void Pinned_bar_in_use_goes_on_to_the_panel()
    {
        Assert.Equal(HotkeyStep.ShowPanel, HotkeyCycle.Next(true, true, true, false));
    }

    [Fact]
    public void Pinned_bar_with_panel_in_front_sends_the_panel_back()
    {
        Assert.Equal(HotkeyStep.PanelBack, HotkeyCycle.Next(true, true, false, true));
    }
}
