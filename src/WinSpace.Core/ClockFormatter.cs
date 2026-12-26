using System.Globalization;

namespace WinSpace.Core;

/// <param name="Day">"" on the same day as you; else "Tomorrow", "Yesterday" or a date.</param>
/// <param name="Offset">Difference from your time ("+5h 30m"); "" when the same.</param>
/// <param name="Zone">Short zone for the card's corner: "UTC", "UTC+5:30", "UTC-4".</param>
/// <param name="ZoneName">The zone's full name as Windows gives it ("India Standard Time", "GMT Summer Time").</param>
public readonly record struct ClockReading(string Time, string Day, string Offset, string Zone = "", string ZoneName = "");

public static class ClockFormatter
{
    public static TimeZoneInfo Resolve(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Equals("Local", StringComparison.OrdinalIgnoreCase))
            return TimeZoneInfo.Local;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    public static bool IsKnown(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Equals("Local", StringComparison.OrdinalIgnoreCase)) return true;
        return TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out _);
    }

    public static ClockReading Read(DateTime utcNow, TimeZoneInfo zone, TimeZoneInfo local, bool use24Hour)
    {
        utcNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var there = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone);
        var here = TimeZoneInfo.ConvertTimeFromUtc(utcNow, local);

        var time = there.ToString(use24Hour ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture);
        var dayDiff = (there.Date - here.Date).Days;
        var day = dayDiff switch
        {
            0 => "",
            1 => "Tomorrow",
            -1 => "Yesterday",
            _ => there.ToString("ddd d MMM", CultureInfo.InvariantCulture),
        };

        var name = zone.IsDaylightSavingTime(there) ? zone.DaylightName : zone.StandardName;
        return new ClockReading(time, day, FormatOffset(there - here), ShortZone(zone, utcNow), name);
    }

    /// <summary>"UTC" for UTC itself, else the offset from it: "UTC+5:30", "UTC-4", "UTC+0".</summary>
    public static string ShortZone(TimeZoneInfo zone, DateTime utcNow)
    {
        if (zone.Id is "UTC" or "Etc/UTC" or "Coordinated Universal Time") return "UTC";
        var o = zone.GetUtcOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
        var sign = o < TimeSpan.Zero ? "-" : "+";
        o = o.Duration();
        return o.Minutes == 0 ? $"UTC{sign}{o.Hours}" : $"UTC{sign}{o.Hours}:{o.Minutes:00}";
    }

    /// <summary>"+5h", "-3h 30m", or "" when the zone matches local time.</summary>
    public static string FormatOffset(TimeSpan diff)
    {
        var minutes = (int)Math.Round(diff.TotalMinutes);
        if (minutes == 0) return "";
        var sign = minutes > 0 ? "+" : "-";
        minutes = Math.Abs(minutes);
        var h = minutes / 60;
        var m = minutes % 60;
        if (h == 0) return $"{sign}{m}m";
        return m == 0 ? $"{sign}{h}h" : $"{sign}{h}h {m}m";
    }
}
