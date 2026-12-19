using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ReliableScheduler.Core;

namespace ReliableScheduler.Service;

/// <summary>
/// Startup reconciliation — the heart of catch-up. Runs before the tick loop:
/// 1. Runs still marked "Running" from a previous instance are marked Interrupted.
/// 2. Jobs whose next slot is in the past get their catch-up policy applied:
///    RunOnce -> execute the missed slot exactly once (deduped against the journal),
///    Skip    -> record a visible Skipped row and move on.
/// Persisted pause state is restored here too.
/// </summary>
public sealed class RecoveryService : BackgroundService
{
    private readonly SqliteStore _store;
    private readonly RunLauncher _launcher;
    private readonly SchedulerState _state;
    private readonly ILogger<RecoveryService> _log;

    public RecoveryService(SqliteStore store, RunLauncher launcher, SchedulerState state, ILogger<RecoveryService> log)
    {
        _store = store;
        _launcher = launcher;
        _state = state;
        _log = log;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            Reconcile();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Startup reconciliation failed");
        }
        return Task.CompletedTask;
    }

    private void Reconcile()
    {
        var now = DateTimeOffset.UtcNow;

        _state.Paused = _store.GetState("paused") == "1";

        foreach (var run in _store.GetUnfinishedRuns())
        {
            run.Status = RunStatus.Interrupted;
            run.FinishedUtc = now;
            run.Detail = "interrupted by service restart";
            _store.UpdateRun(run);
            _store.InsertEvent("Warning", run.JobId, $"A run scheduled {run.ScheduledForUtc:u} was interrupted by a service restart");
            var job = _store.GetJob(run.JobId);
            if (job is null || !job.Enabled) continue;
            switch (job.InterruptedRun)
            {
                case InterruptedRunPolicy.RetryOnRestart when !_state.Paused:
                    // A second interrupted attempt needs review to avoid an endless crash loop.
                    if (_store.CountInterruptedForSlot(job.Id, run.ScheduledForUtc) == 1)
                    {
                        _store.InsertEvent("Warning", job.Id, $"Retrying interrupted run of '{job.Name}' from {run.ScheduledForUtc:u}");
                        _launcher.StartRun(job, run.ScheduledForUtc);
                    }
                    else _store.InsertEvent("Error", job.Id, $"'{job.Name}' was interrupted again; review required before another run");
                    break;
                case InterruptedRunPolicy.Skip:
                    _store.InsertEvent("Info", job.Id, $"Interrupted run of '{job.Name}' skipped per job policy");
                    break;
                default:
                    _store.InsertEvent("Warning", job.Id, $"Interrupted run of '{job.Name}' requires review");
                    break;
            }
        }

        foreach (var job in _store.ListJobs())
        {
            if (!job.Enabled) continue;

            // Jobs with no scheduled slot: initialize (new job, or a Once that already fired).
            if (job.NextRunUtc is null)
            {
                if (job.Schedule is OnceSchedule once && once.AtUtc <= now)
                {
                    CatchUp(job, once.AtUtc, now);
                    continue;
                }
                _store.SetNextRun(job.Id, ScheduleEvaluator.GetNextRunUtc(job.Schedule, now));
                continue;
            }

            if (job.NextRunUtc.Value <= now)
            {
                CatchUp(job, job.NextRunUtc.Value, now);
            }
        }

        if (_state.Paused)
        {
            _log.LogInformation("Scheduler restored in PAUSED state");
        }
        _log.LogInformation("Reconciliation complete");
    }

    private void CatchUp(JobDefinition job, DateTimeOffset missedSlot, DateTimeOffset now)
    {
        // Crash-safe dedup: if a previous instance already ran (or attempted) this slot, do not run it again.
        if (_store.HasRunForSlot(job.Id, missedSlot))
        {
            _log.LogInformation("Slot {Slot} of '{Job}' already has a run recorded; advancing schedule only", missedSlot, job.Name);
            _store.SetNextRun(job.Id, ScheduleEvaluator.GetNextRunUtc(job.Schedule, now));
            return;
        }

        if (job.CatchUp == CatchUpPolicy.RunOnce)
        {
            _store.InsertEvent("Info", job.Id, $"Catching up missed run of '{job.Name}' scheduled {missedSlot:u}");
            _log.LogInformation("Catching up missed slot {Slot} of '{Job}'", missedSlot, job.Name);
            _launcher.StartScheduledRun(job, missedSlot, ScheduleEvaluator.GetNextRunUtc(job.Schedule, now));
        }
        else
        {
            _store.InsertRun(new RunRecord
            {
                JobId = job.Id,
                ScheduledForUtc = missedSlot,
                Status = RunStatus.Skipped,
                Detail = "missed while scheduler unavailable; skipped per policy",
            });
            _store.InsertEvent("Info", job.Id, $"Skipped missed run of '{job.Name}' scheduled {missedSlot:u} (policy: skip)");
            _log.LogInformation("Skipped missed slot {Slot} of '{Job}'", missedSlot, job.Name);
        }

        if (job.CatchUp == CatchUpPolicy.Skip)
            _store.SetNextRun(job.Id, ScheduleEvaluator.GetNextRunUtc(job.Schedule, now));
    }
}
