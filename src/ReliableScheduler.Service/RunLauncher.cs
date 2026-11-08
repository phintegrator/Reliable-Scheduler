using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ReliableScheduler.Core;

namespace ReliableScheduler.Service;

/// <summary>
/// Launches job processes, journals every attempt, enforces timeouts by killing the whole
/// process tree, and applies retry-with-delay. Runs are tracked per job so overlapping
/// starts can be refused.
/// </summary>
public sealed class RunLauncher : IHostedService, IDisposable
{
    private readonly SqliteStore _store;
    private readonly ILogger<RunLauncher> _log;
    private readonly ConcurrentDictionary<Guid, byte> _running = new();
    private readonly List<Task> _tasks = new();
    private readonly object _tasksGate = new();
    private readonly CancellationTokenSource _lifetime = new();

    public RunLauncher(SqliteStore store, ILogger<RunLauncher> log)
    {
        _store = store;
        _log = log;
    }

    public bool IsJobRunning(Guid jobId) => _running.ContainsKey(jobId);

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Fire-and-forget: the run continues in the background; failures are journaled, never thrown.</summary>
    public bool StartRun(JobDefinition job, DateTimeOffset scheduledFor, RunRecord? reservedRun = null)
    {
        if (!_running.TryAdd(job.Id, 0)) return false;
        QueueRun(job, scheduledFor, reservedRun);
        return true;
    }

    public bool StartScheduledRun(JobDefinition job, DateTimeOffset due, DateTimeOffset? next)
    {
        if (!_running.TryAdd(job.Id, 0)) return false;
        try
        {
            var reservation = new RunRecord { JobId = job.Id, ScheduledForUtc = due,
                StartedUtc = DateTimeOffset.UtcNow, Status = RunStatus.Running };
            if (!_store.ReserveAndAdvance(job, due, next, reservation))
            {
                _running.TryRemove(job.Id, out _);
                return false;
            }
            QueueRun(job, due, reservation);
            return true;
        }
        catch
        {
            _running.TryRemove(job.Id, out _);
            throw;
        }
    }

    private void QueueRun(JobDefinition job, DateTimeOffset scheduledFor, RunRecord? reservedRun)
    {
        var task = Task.Run(() => RunWithRetriesAsync(job, scheduledFor, reservedRun, _lifetime.Token));
        lock (_tasksGate)
        {
            _tasks.RemoveAll(t => t.IsCompleted);
            _tasks.Add(task);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _lifetime.Cancel();
        Task[] tasks;
        lock (_tasksGate) tasks = [.. _tasks];
        try
        {
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None);
        }
        catch (Exception ex) when (ex is TimeoutException or AggregateException)
        {
            _log.LogWarning("Some runs did not finish within the shutdown grace period");
        }
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task RunWithRetriesAsync(JobDefinition job, DateTimeOffset scheduledFor, RunRecord? reservedRun, CancellationToken ct)
    {
        SleepGuard.Begin();
        var maxAttempts = 1 + Math.Max(0, job.RetryAttempts);
        try
        {
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                if (ct.IsCancellationRequested) return;

                var (status, exitCode, detail) = await ExecuteOnceAsync(job, scheduledFor, attempt, ct, attempt == 1 ? reservedRun : null);
                if (status == RunStatus.Success) return;

                if (attempt < maxAttempts && !ct.IsCancellationRequested)
                {
                    _store.InsertEvent("Warning", job.Id,
                        $"Job '{job.Name}' attempt {attempt}/{maxAttempts} ended {status}{DescribeOutcome(status, exitCode, detail)}; retrying in {job.RetryDelaySeconds}s");
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, job.RetryDelaySeconds)), ct);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
                else
                {
                    var severity = status == RunStatus.Interrupted ? "Warning" : "Error";
                    var message = status switch
                    {
                        RunStatus.Timeout => $"Job '{job.Name}' timed out after {Math.Max(1, job.TimeoutSeconds)}s",
                        RunStatus.Failed => $"Job '{job.Name}' FAILED (exit {exitCode?.ToString() ?? detail ?? "unknown"}) after {attempt} attempt(s)",
                        RunStatus.Interrupted => $"Job '{job.Name}' was interrupted by service shutdown",
                        _ => $"Job '{job.Name}' ended {status}",
                    };
                    _store.InsertEvent(severity, job.Id, message);
                    _log.LogWarning("{Message}", message);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            // Belt and braces: a launcher bug must never take the scheduler loop down.
            _log.LogError(ex, "Unexpected error while running job '{Job}'", job.Name);
            _store.InsertEvent("Error", job.Id, $"Job '{job.Name}' crashed the runner: {ex.Message}");
        }
        finally
        {
            SleepGuard.End();
            _running.TryRemove(job.Id, out _);
        }
    }

    private static string DescribeOutcome(RunStatus status, int? exitCode, string? detail) => status switch
    {
        RunStatus.Failed => $" (exit {exitCode?.ToString() ?? detail ?? "unknown"})",
        RunStatus.Timeout => $" (>{detail})",
        _ => detail is null ? "" : $" ({detail})",
    };

    private async Task<(RunStatus Status, int? ExitCode, string? Detail)> ExecuteOnceAsync(
        JobDefinition job, DateTimeOffset scheduledFor, int attempt, CancellationToken ct, RunRecord? reservedRun)
    {
        var runId = Guid.NewGuid();
        var logDir = Path.Combine(SqliteStore.LogsDirectory, job.Id.ToString("N"));
        Directory.CreateDirectory(logDir);
        var logFile = Path.Combine(logDir, $"{scheduledFor.UtcDateTime:yyyyMMdd-HHmmss}-{attempt:D2}.log");

        var run = reservedRun ?? new RunRecord
        {
            Id = runId,
            JobId = job.Id,
            ScheduledForUtc = scheduledFor,
            StartedUtc = DateTimeOffset.UtcNow,
            Status = RunStatus.Running,
            Attempts = attempt,
            LogFilePath = logFile,
        };
        run.LogFilePath = logFile;
        if (reservedRun is null) _store.InsertRun(run);
        _log.LogInformation("Job '{Job}' starting (slot {Slot}, attempt {Attempt})", job.Name, scheduledFor, attempt);

        int? exitCode = null;
        string? detail = null;
        RunStatus status;
        Process? process = null;
        Task<string> outTask = Task.FromResult(string.Empty);
        Task<string> errTask = Task.FromResult(string.Empty);

        try
        {
            var workDir = string.IsNullOrWhiteSpace(job.WorkingDirectory)
                ? TryGetDirectory(job.ExePath) ?? Environment.SystemDirectory
                : job.WorkingDirectory;

            var psi = new ProcessStartInfo
            {
                FileName = job.ExePath,
                Arguments = job.Arguments,
                WorkingDirectory = workDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            process = Process.Start(psi) ?? throw new InvalidOperationException("process could not be started");
            outTask = ReadBoundedAsync(process.StandardOutput);
            errTask = ReadBoundedAsync(process.StandardError);
            var exited = process.WaitForExitAsync(ct);
            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(Math.Max(1, job.TimeoutSeconds)), ct);

            var winner = await Task.WhenAny(exited, timeoutTask);
            if (ct.IsCancellationRequested && !exited.IsCompleted)
            {
                throw new OperationCanceledException(ct);
            }
            if (winner == exited)
            {
                await exited;
                exitCode = process.ExitCode;
                status = exitCode == 0 ? RunStatus.Success : RunStatus.Failed;
            }
            else
            {
                TryKillTree(process);
                try { await exited.WaitAsync(TimeSpan.FromSeconds(10)); } catch { /* already dead or unkillable */ }
                status = RunStatus.Timeout;
                detail = $"timeout {Math.Max(1, job.TimeoutSeconds)}s";
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            status = RunStatus.Interrupted;
            detail = "service shutting down";
            if (process is not null) TryKillTree(process);
        }
        catch (Exception ex)
        {
            if (process is not null) TryKillTree(process);
            status = RunStatus.Failed;
            detail = ex.Message;
            _log.LogWarning(ex, "Job '{Job}' could not run", job.Name);
        }

        string stdout = string.Empty, stderr = string.Empty;
        try { stdout = await outTask.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
        try { stderr = await errTask.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }

        run.FinishedUtc = DateTimeOffset.UtcNow;
        WriteRunLog(logFile, job, run, status, exitCode, detail, stdout, stderr);

        run.Status = status;
        run.ExitCode = exitCode;
        run.Detail = detail;
        _store.UpdateRun(run);
        _store.UpdateJobAfterRun(job.Id, status, run.FinishedUtc.Value);
        process?.Dispose();
        _log.LogInformation("Job '{Job}' finished {Status} in {Seconds:F1}s", job.Name, status, (run.FinishedUtc.Value - run.StartedUtc.GetValueOrDefault()).TotalSeconds);
        return (status, exitCode, detail);
    }

    /// <summary>
    /// Poka-yoke against a chatty job: capture at most ~10 MB per stream so one runaway
    /// process can never exhaust service memory. Truncation is noted in the run log.
    /// </summary>
    private const int MaxCapturedChars = 5_000_000;

    private static async Task<string> ReadBoundedAsync(StreamReader reader)
    {
        var sb = new StringBuilder(4096);
        var buffer = new char[4096];
        long total = 0;
        var truncated = false;
        while (true)
        {
            var read = await reader.ReadAsync(buffer, 0, buffer.Length);
            if (read <= 0) break; // end of stream
            total += read;
            if (total <= MaxCapturedChars) sb.Append(buffer, 0, read);
            else truncated = true;
        }
        if (truncated) sb.Append($"\n[output truncated at {MaxCapturedChars} characters]");
        return sb.ToString();
    }

    private static void WriteRunLog(string logFile, JobDefinition job, RunRecord run, RunStatus status,
        int? exitCode, string? detail, string stdout, string stderr)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"job:      {job.Name}");
            sb.AppendLine($"exe:      {job.ExePath} {job.Arguments}");
            sb.AppendLine($"slot:     {run.ScheduledForUtc:O}");
            sb.AppendLine($"attempt:  {run.Attempts}");
            sb.AppendLine($"started:  {run.StartedUtc:O}");
            sb.AppendLine($"finished: {run.FinishedUtc:O}");
            sb.AppendLine($"status:   {status}");
            sb.AppendLine($"exit:     {exitCode?.ToString() ?? "-"}");
            if (!string.IsNullOrEmpty(detail)) sb.AppendLine($"detail:   {detail}");
            sb.AppendLine();
            sb.AppendLine($"--- stdout ({stdout.Length} chars) ---");
            sb.AppendLine(stdout);
            sb.AppendLine($"--- stderr ({stderr.Length} chars) ---");
            sb.AppendLine(stderr);
            File.WriteAllText(logFile, sb.ToString());
        }
        catch
        {
            // Logging must never break job accounting.
        }
    }

    private static string? TryGetDirectory(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            return string.IsNullOrEmpty(dir) ? null : (Directory.Exists(dir) ? dir : null);
        }
        catch
        {
            return null;
        }
    }

    private static void TryKillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Already exited (or access denied); nothing more to do.
        }
    }
}

/// <summary>
/// While any job runs, ask Windows not to put the machine to sleep (ES_SYSTEM_REQUIRED).
/// Ref-counted so concurrent jobs share one power request. Does not block manual sleep.
/// </summary>
internal static class SleepGuard
{
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private static int _count;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint esFlags);

    public static void Begin()
    {
        if (Interlocked.Increment(ref _count) == 1)
        {
            SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED);
        }
    }

    public static void End()
    {
        if (Interlocked.Decrement(ref _count) == 0)
        {
            SetThreadExecutionState(ES_CONTINUOUS);
        }
    }
}
