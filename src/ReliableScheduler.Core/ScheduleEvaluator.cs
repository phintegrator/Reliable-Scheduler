using System.Text.Json;

namespace ReliableScheduler.Core;

public static class ScheduleEvaluator
{
    /// <summary>Next slot strictly after <paramref name="afterUtc"/>; null when the schedule is exhausted (e.g. a past Once).</summary>
    public static DateTimeOffset? GetNextRunUtc(ScheduleSpec spec, DateTimeOffset afterUtc)
    {
        return spec switch
        {
            OnceSchedule once => once.AtUtc > afterUtc ? once.AtUtc : null,
            IntervalSchedule interval => NextInterval(interval, afterUtc),
            DailySchedule daily => NextOnDays(null, daily.LocalTime, afterUtc),
            WeeklySchedule weekly => NextOnDays(weekly.Days, weekly.LocalTime, afterUtc),
            _ => null
        };
    }

    private static DateTimeOffset NextInterval(IntervalSchedule s, DateTimeOffset after)
    {
        var anchor = s.FirstRunUtc ?? after;
        if (anchor > after) return anchor;
        var interval = TimeSpan.FromMinutes(Math.Max(1, s.IntervalMinutes));
        var k = (after - anchor).Ticks / interval.Ticks + 1;
        return anchor + new TimeSpan(k * interval.Ticks);
    }

    private static DateTimeOffset NextOnDays(DayOfWeek[]? days, TimeOnly time, DateTimeOffset after)
    {
        var tz = TimeZoneInfo.Local;
        var afterLocal = TimeZoneInfo.ConvertTime(after, tz);
        var start = DateOnly.FromDateTime(afterLocal.DateTime);
        for (var day = start; day <= start.AddDays(400); day = day.AddDays(1))
        {
            if (days is { Length: > 0 } && !days.Contains(day.DayOfWeek)) continue;
            var candidateUtc = LocalToUtcSafe(day.ToDateTime(time), tz);
            if (candidateUtc > after) return candidateUtc;
        }
        return after.AddDays(7); // unreachable in practice
    }

    /// <summary>
    /// Converts a local wall-clock time to UTC, tolerating DST edge cases:
    /// ambiguous times (fall-back) resolve to the first (standard) occurrence;
    /// skipped times (spring-forward gap) advance minute-by-minute to the next existing wall time.
    /// </summary>
    internal static DateTimeOffset LocalToUtcSafe(DateTime local, TimeZoneInfo tz)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        try
        {
            var utc = TimeZoneInfo.ConvertTimeToUtc(unspecified, tz);
            if (TimeZoneInfo.ConvertTimeFromUtc(utc, tz) == local) return new DateTimeOffset(utc);
        }
        catch (ArgumentException)
        {
            // gap time: fall through to minute-scan
        }

        for (var t = local; DateOnly.FromDateTime(t) == DateOnly.FromDateTime(local); t = t.AddMinutes(1))
        {
            try
            {
                var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(t, DateTimeKind.Unspecified), tz);
                if (TimeZoneInfo.ConvertTimeFromUtc(utc, tz) == t) return new DateTimeOffset(utc);
            }
            catch (ArgumentException)
            {
            }
        }
        return new DateTimeOffset(local, tz.GetUtcOffset(local.AddDays(-1)));
    }
}

public static class JsonDefaults
{
    /// <summary>Single shared options: used on the wire (IPC), for schedule_json in the journal, and everywhere else.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

public static class IpcConstants
{
    public const string PipeName = "ReliableScheduler";
}
