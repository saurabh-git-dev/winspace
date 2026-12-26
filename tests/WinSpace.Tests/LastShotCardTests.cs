using WinSpace.Core;

namespace WinSpace.Tests;

public class LastShotCardTests
{
    private static readonly DateTime Taken = new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Shows_a_fresh_shot()
    {
        Assert.True(LastShotCard.IsVisible(Taken, Taken.AddMinutes(1), null));
        Assert.True(LastShotCard.IsVisible(Taken, Taken.AddMinutes(14.9), null));
    }

    [Fact]
    public void Hides_after_fifteen_minutes()
    {
        Assert.False(LastShotCard.IsVisible(Taken, Taken.AddMinutes(15), null));
        Assert.False(LastShotCard.IsVisible(Taken, Taken.AddHours(3), null));
    }

    [Fact]
    public void Hides_when_closed_until_a_newer_shot()
    {
        var closed = Taken.AddMinutes(2);
        Assert.False(LastShotCard.IsVisible(Taken, Taken.AddMinutes(3), closed));
        // A new shot (or a saved edit) after closing shows the card again.
        Assert.True(LastShotCard.IsVisible(closed.AddMinutes(1), closed.AddMinutes(2), closed));
    }

    [Fact]
    public void No_shot_no_card()
    {
        Assert.False(LastShotCard.IsVisible(null, Taken, null));
    }
}
