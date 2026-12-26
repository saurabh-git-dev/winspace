using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class BadgeDragTests
{
    [Fact]
    public void Press_and_release_without_moving_is_a_click()
    {
        var d = new BadgeDrag();
        d.Press();
        Assert.Equal(BadgeRelease.Click, d.Release());
    }

    [Fact]
    public void Tiny_wobble_is_still_a_click()
    {
        var d = new BadgeDrag();
        d.Press();
        Assert.False(d.Move(1, 2));
        Assert.Equal(BadgeRelease.Click, d.Release());
    }

    [Fact]
    public void Moving_past_the_threshold_is_a_drop()
    {
        var d = new BadgeDrag();
        d.Press();
        Assert.True(d.Move(10, 0));
        Assert.True(d.IsDragging);
        Assert.Equal(BadgeRelease.Drop, d.Release());
        Assert.False(d.IsDragging);
    }

    [Fact]
    public void Once_dragging_small_moves_keep_following()
    {
        var d = new BadgeDrag();
        d.Press();
        d.Move(10, 0);
        Assert.True(d.Move(1, 0));
    }

    [Fact]
    public void Cancel_after_release_does_not_change_the_result()
    {
        // Releasing the mouse capture fires "capture lost"; the drop must already be decided.
        var d = new BadgeDrag();
        d.Press();
        d.Move(0, 20);
        var result = d.Release();
        d.Cancel();
        Assert.Equal(BadgeRelease.Drop, result);
    }

    [Fact]
    public void Cancel_mid_drag_then_release_does_nothing()
    {
        var d = new BadgeDrag();
        d.Press();
        d.Move(0, 20);
        d.Cancel();
        Assert.Equal(BadgeRelease.None, d.Release());
    }

    [Fact]
    public void Moves_without_a_press_are_ignored()
    {
        Assert.False(new BadgeDrag().Move(50, 50));
    }
}
