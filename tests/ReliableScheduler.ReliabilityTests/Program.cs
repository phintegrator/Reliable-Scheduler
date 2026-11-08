using Microsoft.Extensions.Logging.Abstractions;
using ReliableScheduler.Core;
using ReliableScheduler.Service;

var directory = Path.Combine(Path.GetTempPath(), "ReliableScheduler-reliability-" + Guid.NewGuid().ToString("N"));
SqliteStore? openedStore = null;
try
{
    using var store = new SqliteStore(directory);
    openedStore = store;
    var due = DateTimeOffset.UtcNow.AddMinutes(-5);
    var next = DateTimeOffset.UtcNow.AddMinutes(5);
    var job = new JobDefinition
    {
        Name = "atomic reservation", Schedule = new IntervalSchedule(10, due),
        ExePath = Path.Combine(Environment.SystemDirectory, "cmd.exe"), NextRunUtc = due
    };
    store.SaveJob(job);
    var run = new RunRecord { JobId = job.Id, ScheduledForUtc = due, StartedUtc = DateTimeOffset.UtcNow, Status = RunStatus.Running };
    Check(store.ReserveAndAdvance(job, due, next, run), "first reservation");
    Check(!store.ReserveAndAdvance(job, due, next, new RunRecord { JobId = job.Id, ScheduledForUtc = due, StartedUtc = DateTimeOffset.UtcNow }), "duplicate reservation rejected");
    Check(store.GetJob(job.Id)?.NextRunUtc == next, "cursor advanced atomically");
    Check(store.GetRuns(job.Id, 10).Count == 1, "one journal row");
    var staleJob = new JobDefinition { Id = job.Id, NextRunUtc = due };
    var staleSlot = due.AddMinutes(1);
    Check(!store.ReserveAndAdvance(staleJob, staleSlot, next.AddMinutes(1),
        new RunRecord { JobId = job.Id, ScheduledForUtc = staleSlot, StartedUtc = DateTimeOffset.UtcNow }), "stale cursor rejected");
    Check(store.GetRuns(job.Id, 10).Count == 1, "failed reservation rolled back");
    Console.WriteLine("Atomic reservation PASS");

    var scheduled = new JobDefinition
    {
        Name = "scheduled tick", Schedule = new IntervalSchedule(1, due), NextRunUtc = due,
        ExePath = Path.Combine(Environment.SystemDirectory, "cmd.exe"), Arguments = "/c exit 0"
    };
    store.SaveJob(scheduled);
    var tickState = new SchedulerState();
    using var tickLauncher = new RunLauncher(store, NullLogger<RunLauncher>.Instance);
    var loop = new SchedulerLoop(store, tickLauncher, tickState, NullLogger<SchedulerLoop>.Instance);
    var tick = typeof(SchedulerLoop).GetMethod("Tick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    tick.Invoke(loop, [CancellationToken.None]);
    var tickDeadline = DateTime.UtcNow.AddSeconds(10);
    while (DateTime.UtcNow < tickDeadline && !store.GetRuns(scheduled.Id, 10).Any(r => r.Status == RunStatus.Success))
        await Task.Delay(100);
    Check(store.GetRuns(scheduled.Id, 10).Single().Status == RunStatus.Success, "scheduled tick executed");
    Check(store.GetJob(scheduled.Id)?.NextRunUtc > due, "scheduled tick advanced cursor");
    Check(store.GetRuns(scheduled.Id, 10).Single().LogFilePath is not null, "scheduled run log path stored");
    Console.WriteLine("Scheduled tick PASS");
    await tickLauncher.StopAsync(CancellationToken.None);

    var state = new SchedulerState();
    using var launcher = new RunLauncher(store, NullLogger<RunLauncher>.Instance);
    var recovery = new RecoveryService(store, launcher, state, NullLogger<RecoveryService>.Instance);
    await recovery.StartAsync(CancellationToken.None);
    await Task.Delay(200);
    Check(store.GetRuns(job.Id, 10).Single().Status == RunStatus.Interrupted, "review policy marks interruption");
    Check(store.GetRuns(job.Id, 10).Count == 1, "review policy does not rerun");
    Console.WriteLine("Require review recovery PASS");

    var retry = new JobDefinition
    {
        Name = "retry after restart", Schedule = new OnceSchedule(next), NextRunUtc = next,
        ExePath = Path.Combine(Environment.SystemDirectory, "cmd.exe"), Arguments = "/c exit 0",
        InterruptedRun = InterruptedRunPolicy.RetryOnRestart
    };
    store.SaveJob(retry);
    store.InsertRun(new RunRecord { JobId = retry.Id, ScheduledForUtc = due, StartedUtc = DateTimeOffset.UtcNow, Status = RunStatus.Running });
    var secondRecovery = new RecoveryService(store, launcher, state, NullLogger<RecoveryService>.Instance);
    await secondRecovery.StartAsync(CancellationToken.None);
    var deadline = DateTime.UtcNow.AddSeconds(10);
    while (DateTime.UtcNow < deadline && !store.GetRuns(retry.Id, 10).Any(r => r.Status == RunStatus.Success))
        await Task.Delay(100);
    Check(store.GetRuns(retry.Id, 10).Any(r => r.Status == RunStatus.Success), "interrupted run retried");
    Console.WriteLine("Retry after restart PASS");

    var skip = new JobDefinition
    {
        Name = "skip after restart", Schedule = new OnceSchedule(next), NextRunUtc = next,
        ExePath = Path.Combine(Environment.SystemDirectory, "cmd.exe"), Arguments = "/c exit 0",
        InterruptedRun = InterruptedRunPolicy.Skip
    };
    store.SaveJob(skip);
    store.InsertRun(new RunRecord { JobId = skip.Id, ScheduledForUtc = due, StartedUtc = DateTimeOffset.UtcNow, Status = RunStatus.Running });
    await new RecoveryService(store, launcher, state, NullLogger<RecoveryService>.Instance).StartAsync(CancellationToken.None);
    await Task.Delay(200);
    Check(store.GetRuns(skip.Id, 10).Count == 1 && store.GetRuns(skip.Id, 10)[0].Status == RunStatus.Interrupted, "skip policy does not rerun");
    Console.WriteLine("Skip interrupted recovery PASS");

    var repeat = new JobDefinition
    {
        Name = "second interruption", Schedule = new OnceSchedule(next), NextRunUtc = next,
        ExePath = Path.Combine(Environment.SystemDirectory, "cmd.exe"), Arguments = "/c exit 0",
        InterruptedRun = InterruptedRunPolicy.RetryOnRestart
    };
    store.SaveJob(repeat);
    store.InsertRun(new RunRecord { JobId = repeat.Id, ScheduledForUtc = due, StartedUtc = due, FinishedUtc = due.AddSeconds(1), Status = RunStatus.Interrupted });
    store.InsertRun(new RunRecord { JobId = repeat.Id, ScheduledForUtc = due, StartedUtc = DateTimeOffset.UtcNow, Status = RunStatus.Running });
    await new RecoveryService(store, launcher, state, NullLogger<RecoveryService>.Instance).StartAsync(CancellationToken.None);
    await Task.Delay(200);
    Check(store.GetRuns(repeat.Id, 10).Count == 2 && store.GetRuns(repeat.Id, 10).All(r => r.Status == RunStatus.Interrupted), "second interruption requires review");
    Console.WriteLine("Repeated interruption guard PASS");

    var missed = new JobDefinition
    {
        Name = "multiple missed intervals", Schedule = new IntervalSchedule(1, due), NextRunUtc = due,
        ExePath = Path.Combine(Environment.SystemDirectory, "cmd.exe"), Arguments = "/c exit 0",
        CatchUp = CatchUpPolicy.RunOnce
    };
    store.SaveJob(missed);
    await new RecoveryService(store, launcher, state, NullLogger<RecoveryService>.Instance).StartAsync(CancellationToken.None);
    var missedDeadline = DateTime.UtcNow.AddSeconds(10);
    while (DateTime.UtcNow < missedDeadline && !store.GetRuns(missed.Id, 10).Any(r => r.Status == RunStatus.Success))
        await Task.Delay(100);
    Check(store.GetRuns(missed.Id, 10).Count == 1, "one catch-up run for several missed slots");
    Check(store.GetJob(missed.Id)?.NextRunUtc > DateTimeOffset.UtcNow, "catch-up cursor advanced beyond missed slots");
    Console.WriteLine("Multiple missed intervals PASS");
    await launcher.StopAsync(CancellationToken.None);
}
finally
{
    openedStore?.Dispose();
    var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    if (Path.GetFullPath(directory).StartsWith(parent, StringComparison.OrdinalIgnoreCase))
        Directory.Delete(directory, recursive: true);
}

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception($"FAIL: {name}");
}
