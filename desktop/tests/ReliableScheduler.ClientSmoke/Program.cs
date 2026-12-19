using System.Diagnostics;
using ReliableScheduler.Core;
using ReliableScheduler.Tray;

if (args.Length is < 1 or > 2) throw new ArgumentException("Pass the agent executable and optionally a read-only legacy scheduler database");
var binary = Path.GetFullPath(args[0]);
var state = Path.Combine(Path.GetTempPath(), "ReliableSchedulerClientSmoke-" + Guid.NewGuid().ToString("N"));
var pipe = "ReliableSchedulerClientSmoke-" + Guid.NewGuid().ToString("N");
var client = new IpcClient(pipe);
Directory.CreateDirectory(state);
Process Start()
{
    var start = new ProcessStartInfo(binary) { UseShellExecute = false, CreateNoWindow = true };
    start.ArgumentList.Add("--local");
    start.ArgumentList.Add("--state-dir");
    start.ArgumentList.Add(state);
    start.Environment["RELIABLE_SCHEDULER_PIPE"] = pipe;
    return Process.Start(start) ?? throw new Exception("Could not start worker");
}
static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
static T Await<T>(Func<T> read, Func<T,bool> ready)
{
    var deadline = DateTime.UtcNow.AddSeconds(30);
    Exception? last = null;
    do
    {
        try { var value = read(); if (ready(value)) return value; }
        catch (Exception ex) { last = ex; }
        Thread.Sleep(300);
    } while (DateTime.UtcNow < deadline);
    throw new Exception("State did not arrive before timeout", last);
}
Process? worker = null;
try
{
    worker = Start();
    var ping = Await(client.Ping, status => status.Version.StartsWith("Rust"));
    Require(ping.Mode == "Console", "Wrong worker mode");
    var executable = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    var job = new JobDefinition { Name = "Native client smoke", Enabled = false, ExePath = executable, Arguments = "/D /C echo client-ipc-ok", Schedule = new IntervalSchedule(60, DateTimeOffset.UtcNow.AddHours(1)), TimeoutSeconds = 10 };
    var saved = client.SaveJob(job);
    Require(saved.Id == job.Id && saved.ExePath == executable && saved.Arguments == job.Arguments, "Job definition did not round-trip");
    var listed = client.ListJobs().Single();
    Require(listed.Job.Id == job.Id, "List jobs failed");
    Require(listed.NextRunLocal is { } slot && slot.Offset == TimeZoneInfo.Local.GetUtcOffset(slot.UtcDateTime), "Next slot is not in the host-local timezone");
    client.SetPaused(true);
    Require(client.Ping().Paused, "Pause was not persisted");
    var id = client.RunNow(job.Id);
    var run = Await(() => client.GetRuns(job.Id, 20).Single(r => r.Id == id), r => r.Status == RunStatus.Success);
    Require(run.ExitCode == 0 && run.Attempts == 1, "Unexpected run result");
    Require(client.GetAttempts(id).Single().Stdout.Contains("client-ipc-ok"), "Captured command output missing");
    var failing = job with { Id = Guid.NewGuid(), Name = "Native client retry smoke", Arguments = "/D /C exit /b 7", RetryAttempts = 1, RetryDelaySeconds = 3 };
    client.SaveJob(failing);
    var failedId = client.RunNow(failing.Id);
    var retried = Await(() => client.GetRuns(failing.Id, 20).Single(r => r.Id == failedId), r => r.Status == RunStatus.RetryWaiting);
    Require(retried.RetryAtUtc is not null, "Retry delay was not exposed to the client");
    var failed = Await(() => client.GetRuns(failing.Id, 20).Single(r => r.Id == failedId), r => r.Status == RunStatus.Failed);
    Require(failed.Attempts == 2 && failed.ExitCode == 7 && client.GetAttempts(failedId).Length == 2, "Retry history missing");
    Require(client.GetEvents(0).Any(e => e.JobId == failing.Id && e.Severity == "Error"), "Failure event missing");
    client.DeleteJob(failing.Id);
    client.StopStandaloneWorker();
    Require(worker.WaitForExit(15000), "Worker did not stop");
    worker.Dispose();
    worker = Start();
    Require(Await(client.Ping, status => status.Paused).Paused, "Pause lost on worker restart");
    Require(client.GetRuns(job.Id, 20).Single().Id == id, "History lost after restart");
    client.SetPaused(false);
    client.SetEnabled(job.Id, true);
    Require(client.ListJobs().Single().Job.Enabled, "Enable failed");
    client.DeleteJob(job.Id);
    Require(client.ListJobs().Length == 0, "Delete failed");
    Require(client.GetRuns(job.Id, 20).Length == 1, "Deleting job erased history");
    if (args.Length == 2)
    {
        var legacy = Path.GetFullPath(args[1]);
        var imported = client.ImportLegacy(legacy);
        Require(client.ListJobs().Length == imported.Added && client.ListJobs().All(j => !j.Job.Enabled), "Legacy imports must be disabled");
        var repeated = client.ImportLegacy(legacy);
        Require(repeated.Added == 0, "Legacy import duplicated a job");
        Console.WriteLine($"Legacy definitions: imported {imported.Added}, skipped {imported.Skipped}; repeated import added zero.");
        foreach (var issue in imported.Issues) Console.WriteLine(issue);
    }
    Console.WriteLine("PASS: C# named-pipe client -> Rust worker, real execution, captured output, pause, worker restart, persistence and deletion.");
}
finally
{
    if (worker is not null && !worker.HasExited)
    {
        try { client.StopStandaloneWorker(); } catch { }
        if (!worker.WaitForExit(15000)) worker.Kill(entireProcessTree: true);
    }
    worker?.Dispose();
    Console.WriteLine($"Smoke journal: {state}");
}
