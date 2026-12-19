using System.Text.Json.Serialization;

namespace ReliableScheduler.Core;

public enum ScheduleType
{
    Once,
    Interval,
    Daily,
    Weekly
}

public enum CatchUpPolicy
{
    /// <summary>If a scheduled slot was missed (sleep, downtime), run it once as soon as possible.</summary>
    RunOnce = 0,
    /// <summary>If a scheduled slot was missed by more than the grace period, skip it and continue with the next slot.</summary>
    Skip = 1
}

public enum InterruptedRunPolicy
{
    RequireReview = 0,
    RetryOnRestart = 1,
    Skip = 2
}

public enum RunStatus
{
    Running,
    Success,
    Failed,
    Timeout,
    Interrupted,
    Skipped,
    Queued,
    RetryWaiting
}

/// <summary>Schedule specification. Discriminated by $type in JSON; stored per job in the journal.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(OnceSchedule), "once")]
[JsonDerivedType(typeof(IntervalSchedule), "interval")]
[JsonDerivedType(typeof(DailySchedule), "daily")]
[JsonDerivedType(typeof(WeeklySchedule), "weekly")]
public abstract record ScheduleSpec;

public record OnceSchedule(DateTimeOffset AtUtc) : ScheduleSpec;

/// <param name="IntervalMinutes">Interval in minutes (1 minimum).</param>
/// <param name="FirstRunUtc">Anchor of the sequence; null means "start from job creation time".</param>
public record IntervalSchedule(int IntervalMinutes, DateTimeOffset? FirstRunUtc = null) : ScheduleSpec;

/// <summary>Every day at a fixed local wall-clock time (DST-safe: re-derived from local time each occurrence).</summary>
public record DailySchedule(TimeOnly LocalTime) : ScheduleSpec;

/// <summary>On the given weekdays at a fixed local wall-clock time. Empty Days = every day.</summary>
public record WeeklySchedule(TimeOnly LocalTime, DayOfWeek[] Days) : ScheduleSpec;

public record JobDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public ScheduleSpec Schedule { get; set; } = new IntervalSchedule(60);
    public string ExePath { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    /// <summary>Hard limit; the whole process tree is killed when exceeded. 0 = default 1 hour.</summary>
    public int TimeoutSeconds { get; set; } = 3600;
    /// <summary>Additional attempts after the first one fails. 0 = no retries.</summary>
    public int RetryAttempts { get; set; } = 0;
    public int RetryDelaySeconds { get; set; } = 60;
    public CatchUpPolicy CatchUp { get; set; } = CatchUpPolicy.RunOnce;
    public InterruptedRunPolicy InterruptedRun { get; set; } = InterruptedRunPolicy.RequireReview;
    /// <summary>Next scheduled slot; the single source of truth for "what is due". Null = unscheduled.</summary>
    public DateTimeOffset? NextRunUtc { get; set; }
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastRunUtc { get; set; }
    public RunStatus? LastStatus { get; set; }
}

public record RunRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobId { get; set; }
    /// <summary>The scheduled slot this run belongs to (retries share it).</summary>
    public DateTimeOffset ScheduledForUtc { get; set; }
    public DateTimeOffset? StartedUtc { get; set; }
    public DateTimeOffset? FinishedUtc { get; set; }
    public RunStatus Status { get; set; }
    public int? ExitCode { get; set; }
    public int Attempts { get; set; } = 1;
    public string? LogFilePath { get; set; }
    public string? Detail { get; set; }
    public string? Trigger { get; set; }
    public DateTimeOffset? RetryAtUtc { get; set; }
}

public record EventRecord
{
    public long Id { get; set; }
    public DateTimeOffset Utc { get; set; }
    /// <summary>Info | Warning | Error</summary>
    public string Severity { get; set; } = "Info";
    public Guid? JobId { get; set; }
    public string Message { get; set; } = "";
}

public record ServiceStatusInfo(
    string Version,
    DateTimeOffset StartedUtc,
    DateTimeOffset? LastTickUtc,
    bool Paused,
    int JobCount,
    string Mode);

public static class ScheduleDescriber
{
    public static string Describe(ScheduleSpec spec)
    {
        var local = TimeZoneInfo.Local;
        return spec switch
        {
            OnceSchedule o => $"Once at {TimeZoneInfo.ConvertTime(o.AtUtc, local):yyyy-MM-dd HH:mm}",
            IntervalSchedule i => $"Every {DescribeInterval(i.IntervalMinutes)}",
            DailySchedule d => $"Daily at {d.LocalTime:hh\\:mm}",
            WeeklySchedule w => $"Weekly ({DaysText(w.Days)}) at {w.LocalTime:hh\\:mm}",
            _ => "?"
        };
    }

    public static string DescribeInterval(int minutes)
    {
        if (minutes % (24 * 60) == 0 && minutes >= 24 * 60)
        {
            var days = minutes / (24 * 60);
            return days == 1 ? "day" : $"{days} days";
        }
        if (minutes % 60 == 0 && minutes >= 60)
        {
            var hours = minutes / 60;
            return hours == 1 ? "hour" : $"{hours} hours";
        }
        return minutes == 1 ? "minute" : $"{minutes} minutes";
    }

    private static string DaysText(DayOfWeek[] days)
    {
        if (days.Length == 0) return "every day";
        var order = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };
        var sorted = order.Where(days.Contains);
        return days.Length == 7 ? "every day" : string.Join(", ", sorted.Select(d => d.ToString()[..3]));
    }
}

public record RunAttempt(int Attempt, RunStatus Status, DateTimeOffset StartedUtc, DateTimeOffset? FinishedUtc, int? ExitCode, string Stdout, string Stderr);
public record ImportResult(int Added, int Skipped, string[] Issues);
