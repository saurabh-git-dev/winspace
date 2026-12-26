using WinSpace.Core;

namespace WinSpace.Tests;

public class ClockFormatterTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly TimeZoneInfo PlusFiveThirty =
        TimeZoneInfo.CreateCustomTimeZone("Test+0530", TimeSpan.FromMinutes(330), "Test+0530", "Test+0530");
    private static readonly TimeZoneInfo MinusFive =
        TimeZoneInfo.CreateCustomTimeZone("Test-05", TimeSpan.FromHours(-5), "Test-05", "Test-05");

    [Fact]
    public void Formats_24_hour_time()
    {
        var r = ClockFormatter.Read(new DateTime(2026, 12, 26, 14, 7, 0, DateTimeKind.Utc), Utc, Utc, use24Hour: true);
        Assert.Equal("14:07", r.Time);
        Assert.Equal("", r.Day); // same day as you: nothing to say
        Assert.Equal("", r.Offset);
        Assert.Equal("UTC", r.Zone);
    }

    [Fact]
    public void Short_zone_is_the_offset_from_utc()
    {
        var now = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("UTC+5:30", ClockFormatter.ShortZone(PlusFiveThirty, now));
        Assert.Equal("UTC-5", ClockFormatter.ShortZone(MinusFive, now));
        Assert.Equal("UTC", ClockFormatter.ShortZone(TimeZoneInfo.Utc, now));
        Assert.Equal("Test+0530", ClockFormatter.Read(now, PlusFiveThirty, Utc, true).ZoneName);
    }

    [Fact]
    public void Formats_12_hour_time()
    {
        var r = ClockFormatter.Read(new DateTime(2026, 12, 26, 14, 7, 0, DateTimeKind.Utc), Utc, Utc, use24Hour: false);
        Assert.Equal("2:07 PM", r.Time);
    }

    [Fact]
    public void Shows_tomorrow_and_half_hour_offsets()
    {
        var r = ClockFormatter.Read(new DateTime(2026, 12, 26, 20, 0, 0, DateTimeKind.Utc), PlusFiveThirty, Utc, true);
        Assert.Equal("01:30", r.Time);
        Assert.Equal("Tomorrow", r.Day);
        Assert.Equal("+5h 30m", r.Offset);
    }

    [Fact]
    public void Shows_yesterday_and_negative_offsets()
    {
        var r = ClockFormatter.Read(new DateTime(2026, 12, 26, 2, 0, 0, DateTimeKind.Utc), MinusFive, Utc, true);
        Assert.Equal("21:00", r.Time);
        Assert.Equal("Yesterday", r.Day);
        Assert.Equal("-5h", r.Offset);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(30, "+30m")]
    [InlineData(-45, "-45m")]
    [InlineData(60, "+1h")]
    [InlineData(-570, "-9h 30m")]
    public void Formats_offsets(int minutes, string expected)
    {
        Assert.Equal(expected, ClockFormatter.FormatOffset(TimeSpan.FromMinutes(minutes)));
    }

    [Fact]
    public void Resolves_local_iana_and_windows_ids()
    {
        Assert.Equal(TimeZoneInfo.Local, ClockFormatter.Resolve("Local"));
        Assert.Equal(TimeZoneInfo.Local, ClockFormatter.Resolve(null));
        Assert.NotEqual(TimeZoneInfo.Utc, ClockFormatter.Resolve("Asia/Tokyo"));
        Assert.NotEqual(TimeZoneInfo.Utc, ClockFormatter.Resolve("Tokyo Standard Time"));
    }

    [Fact]
    public void Unknown_zone_falls_back_to_utc()
    {
        Assert.Equal(TimeZoneInfo.Utc, ClockFormatter.Resolve("Mars/Olympus_Mons"));
        Assert.False(ClockFormatter.IsKnown("Mars/Olympus_Mons"));
        Assert.True(ClockFormatter.IsKnown("Europe/London"));
    }
}
