using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ReliableScheduler.Core;

namespace ReliableScheduler.Service;

/// <summary>
/// The tick loop. Every 15 seconds: find enabled jobs whose next slot is due, start them
/// (or skip per catch-up policy when the slot is ancient), and advance the schedule.
/// While the machine sleeps the loop simply stops ticking; on wake the same due-check
/// performs the catch-up, so sleep and downtime are handled by one mechanism.
/// </summary>
public sealed class SchedulerLoop : BackgroundService
{
    /// <summary>Slots overdue by more than this are treated as "missed" by the Skip policy.</summary>
    public static readonly TimeSpan MissedGrace = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(15);

    private readonly SqliteStore _store;
    private readonly RunLauncher _launcher;
    private readonly SchedulerState _state;
    private readonly ILogger<SchedulerLoop> _log;

    public SchedulerLoop(SqliteStore store, RunLauncher launcher, SchedulerState state, ILogger<SchedulerLoop> log)
    {
        _store = store;
        _launcher = launcher;
        _state = state;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _log.LogInformation("Scheduler loop started (tick {Interval}s)", TickInterval.TotalSeconds);
        using var timer = new PeriodicTimer(TickInterval);
        while (true)
        {
            try
            {
                Tick(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Tick failed");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        _log.LogInformation("Scheduler loop stopped");
    }

    private void Tick(CancellationToken ct)
    {
        _state.LastTickUtc = DateTimeOffset.UtcNow;
        if (_state.Paused) return;

        var now = DateTimeOffset.UtcNow;
        foreach (var job in _store.ListJobs())
        {
            ct.ThrowIfCancellationRequested();
            if (!job.Enabled || job.NextRunUtc is null || job.NextRunUtc.Value > now) continue;

            var due = job.NextRunUtc.Value;
            var overdue = now - due;

            if (_store.HasRunForSlot(job.Id, due))
            {
                _store.SetNextRun(job.Id, ScheduleEvaluator.GetNextRunUtc(job.Schedule, now));
                continue;
            }

            if (_launcher.IsJobRunning(job.Id))
            {
                _store.InsertRun(new RunRecord
                {
                    JobId = job.Id,
                    ScheduledForUtc = due,
                    Status = RunStatus.Skipped,
                    Detail = "previous run still active",
                });
                _store.InsertEvent("Warning", job.Id, $"Job '{job.Name}' skipped slot {due:u}: previous run still active");
                _store.SetNextRun(job.Id, ScheduleEvaluator.GetNextRunUtc(job.Schedule, now));
            }
            else if (job.CatchUp == CatchUpPolicy.Skip && overdue > MissedGrace)
            {
                _store.InsertRun(new RunRecord
                {
                    JobId = job.Id,
                    ScheduledForUtc = due,
                    Status = RunStatus.Skipped,
                    Detail = $"missed by {overlapText(overdue)}; skipped per policy",
                });
                _store.InsertEvent("Info", job.Id, $"Job '{job.Name}' skipped slot {due:u} (missed by {overlapText(overdue)})");
                _store.SetNextRun(job.Id, ScheduleEvaluator.GetNextRunUtc(job.Schedule, now));
            }
            else
            {
                _store.InsertEvent("Info", job.Id, $"Job '{job.Name}' starting (slot {due:u}{(overdue > MissedGrace ? $", catching up, missed by {overlapText(overdue)}" : "")})");
                if (!_launcher.StartScheduledRun(job, due, ScheduleEvaluator.GetNextRunUtc(job.Schedule, now)))
                    _log.LogWarning("Job {Job} could not reserve its run slot", job.Name);
            }
        }
    }

    private static string overlapText(TimeSpan overdue)
    {
        if (overdue.TotalMinutes < 2) return $"{(int)overdue.TotalSeconds}s";
        if (overdue.TotalHours < 2) return $"{(int)overdue.TotalMinutes} min";
        if (overdue.TotalDays < 2) return $"{(int)overdue.TotalHours} h";
        return $"{(int)overdue.TotalDays} d";
    }
}
