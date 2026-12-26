using WinSpace.Core;

namespace WinSpace.Tests;

public class DoubleTapDetectorTests
{
    private const uint LCtrl = 0xA2, RCtrl = 0xA3, LAlt = 0xA4, C = 0x43, V = 0x56;

    private static DoubleTapDetector Ctrl() => new(DoubleTapDetector.KeysFor("Ctrl"));

    /// <summary>Plays (key, down, time) events and returns the times at which a double tap fired.</summary>
    private static List<long> Play(DoubleTapDetector d, params (uint Vk, bool Down, long T)[] events) =>
        events.Where(e => d.OnKey(e.Vk, e.Down, e.T)).Select(e => e.T).ToList();

    [Fact]
    public void Two_quick_taps_fire_on_the_second_release()
    {
        var fired = Play(Ctrl(), (LCtrl, true, 0), (LCtrl, false, 80), (LCtrl, true, 200), (LCtrl, false, 270));
        Assert.Equal(new long[] { 270 }, fired);
    }

    [Fact]
    public void Left_then_right_ctrl_also_counts()
    {
        var fired = Play(Ctrl(), (LCtrl, true, 0), (LCtrl, false, 80), (RCtrl, true, 200), (RCtrl, false, 260));
        Assert.Single(fired);
    }

    [Fact]
    public void A_single_tap_does_nothing()
    {
        Assert.Empty(Play(Ctrl(), (LCtrl, true, 0), (LCtrl, false, 80)));
    }

    [Fact]
    public void Ctrl_c_then_ctrl_v_does_not_fire()
    {
        var fired = Play(Ctrl(),
            (LCtrl, true, 0), (C, true, 40), (C, false, 80), (LCtrl, false, 120),
            (LCtrl, true, 200), (V, true, 240), (V, false, 280), (LCtrl, false, 300));
        Assert.Empty(fired);
    }

    [Fact]
    public void Ctrl_c_followed_by_a_tap_does_not_fire()
    {
        var fired = Play(Ctrl(),
            (LCtrl, true, 0), (C, true, 40), (C, false, 80), (LCtrl, false, 120),
            (LCtrl, true, 200), (LCtrl, false, 260));
        Assert.Empty(fired);
    }

    [Fact]
    public void A_key_between_the_taps_cancels()
    {
        var fired = Play(Ctrl(), (LCtrl, true, 0), (LCtrl, false, 80), (C, true, 120), (C, false, 150), (LCtrl, true, 200), (LCtrl, false, 260));
        Assert.Empty(fired);
    }

    [Fact]
    public void Slow_second_tap_does_not_fire()
    {
        var fired = Play(Ctrl(), (LCtrl, true, 0), (LCtrl, false, 80), (LCtrl, true, 600), (LCtrl, false, 660));
        Assert.Empty(fired);
    }

    [Fact]
    public void Slow_tap_can_start_a_new_double_tap()
    {
        var fired = Play(Ctrl(),
            (LCtrl, true, 0), (LCtrl, false, 80),
            (LCtrl, true, 600), (LCtrl, false, 660),   // too late: becomes the new first tap
            (LCtrl, true, 800), (LCtrl, false, 860));
        Assert.Equal(new long[] { 860 }, fired);
    }

    [Fact]
    public void Holding_ctrl_is_not_a_tap()
    {
        var fired = Play(Ctrl(), (LCtrl, true, 0), (LCtrl, false, 900), (LCtrl, true, 1000), (LCtrl, false, 1060));
        Assert.Empty(fired);
    }

    [Fact]
    public void Auto_repeat_while_held_is_ignored()
    {
        var fired = Play(Ctrl(),
            (LCtrl, true, 0), (LCtrl, true, 30), (LCtrl, true, 60), (LCtrl, false, 90),
            (LCtrl, true, 200), (LCtrl, false, 250));
        Assert.Single(fired);
    }

    [Fact]
    public void Triple_tap_fires_once()
    {
        var fired = Play(Ctrl(),
            (LCtrl, true, 0), (LCtrl, false, 50), (LCtrl, true, 120), (LCtrl, false, 170), (LCtrl, true, 240), (LCtrl, false, 290));
        Assert.Equal(new long[] { 170 }, fired);
    }

    [Fact]
    public void Key_releases_of_other_keys_do_not_cancel()
    {
        // e.g. letting go of a letter key just after the first tap started
        var fired = Play(Ctrl(), (LCtrl, true, 0), (C, false, 20), (LCtrl, false, 80), (LCtrl, true, 200), (LCtrl, false, 260));
        Assert.Single(fired);
    }

    [Fact]
    public void Left_alt_setting_ignores_ctrl_and_right_alt()
    {
        var d = new DoubleTapDetector(DoubleTapDetector.KeysFor("LeftAlt"));
        Assert.Empty(Play(d, (LCtrl, true, 0), (LCtrl, false, 50), (LCtrl, true, 100), (LCtrl, false, 150)));
        Assert.Empty(Play(d, (0xA5, true, 300), (0xA5, false, 350), (0xA5, true, 400), (0xA5, false, 450)));
        Assert.Single(Play(d, (LAlt, true, 600), (LAlt, false, 650), (LAlt, true, 700), (LAlt, false, 750)));
    }

    [Theory]
    [InlineData("Ctrl", true)]
    [InlineData("leftalt", true)]
    [InlineData("Off", true)]
    [InlineData("off", true)]
    [InlineData("Banana", false)]
    [InlineData(null, false)]
    public void Validates_settings(string? value, bool valid)
    {
        Assert.Equal(valid, DoubleTapDetector.IsValidSetting(value));
    }

    [Fact]
    public void Off_watches_no_keys_and_bad_values_fall_back_to_ctrl()
    {
        Assert.Empty(DoubleTapDetector.KeysFor("Off"));
        var config = new AppConfig { Hotkeys = new HotkeyConfig { DoubleTap = "Banana" } }.Normalize();
        Assert.Equal("Ctrl", config.Hotkeys.DoubleTap);
        Assert.Equal("Ctrl", new AppConfig().Normalize().Hotkeys.DoubleTap);
    }
}
