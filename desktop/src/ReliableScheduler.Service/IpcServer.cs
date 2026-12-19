using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ReliableScheduler.Core;

namespace ReliableScheduler.Service;

/// <summary>
/// Named-pipe JSON server. One request/response per connection; clients connect, send a
/// line, read a line, disconnect. ACL grants BUILTIN\Users read/write so the tray app
/// (running unelevated) can talk to the LocalSystem service.
/// </summary>
public sealed class IpcServer : BackgroundService
{
    private readonly SqliteStore _store;
    private readonly RunLauncher _launcher;
    private readonly SchedulerState _state;
    private readonly ILogger<IpcServer> _log;

    public IpcServer(SqliteStore store, RunLauncher launcher, SchedulerState state, ILogger<IpcServer> log)
    {
        _store = store;
        _launcher = launcher;
        _state = state;
        _log = log;
    }

    // The server instance is created ONCE and reused (accept -> serve -> disconnect -> accept).
    // Repeated CreateNamedPipe calls have proven flaky in restricted environments; a single
    // long-lived instance avoids that entirely. The ACL decision is latched so we never mix
    // security descriptors across instances (mixing causes persistent ERROR_ACCESS_DENIED).
    private NamedPipeServerStream? _server;
    private bool _useCustomAcl = true;
    private bool _aclDecided;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _log.LogInformation("IPC server listening on pipe '{Pipe}'", IpcConstants.PipeName);
        while (!stoppingToken.IsCancellationRequested)
        {
            if (_server is null)
            {
                try
                {
                    _server = CreateServer();
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "Pipe creation failed; retrying");
                    try { await Task.Delay(2000, stoppingToken); } catch (OperationCanceledException) { break; }
                    continue;
                }
            }

            var server = _server;
            try
            {
                await server.WaitForConnectionAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Pipe WaitForConnection failed; recreating pipe");
                _server.Dispose();
                _server = null;
                try { await Task.Delay(2000, stoppingToken); } catch (OperationCanceledException) { break; }
                continue;
            }

            try
            {
                await ServeOneAsync(server);
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "IPC client session ended with error");
            }

            try
            {
                server.Disconnect();
            }
            catch
            {
                // client already gone
            }
        }
    }

    private const int MaxRequestChars = 1_000_000;

    /// <summary>Poka-yoke: bound request size so a runaway client cannot exhaust service memory.</summary>
    private static async Task<string?> ReadLineCappedAsync(TextReader reader, int cap)
    {
        var sb = new System.Text.StringBuilder(256);
        while (true)
        {
            var ch = reader.Read();
            if (ch == -1) return sb.Length == 0 ? null : sb.ToString();
            if (ch == '\n') return sb.ToString();
            if (ch != '\r') sb.Append((char)ch);
            if (sb.Length > cap) throw new InvalidOperationException($"Request too large (>{cap} characters).");
        }
    }

    /// <summary>Serves one request on the shared pipe instance; the accept loop owns the stream.</summary>
    private async Task ServeOneAsync(NamedPipeServerStream server)
    {
        var utf8NoBom = new System.Text.UTF8Encoding(false);
        await using var writer = new StreamWriter(server, utf8NoBom, bufferSize: 1024, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(server, utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);

        string? line;
        try
        {
            line = await ReadLineCappedAsync(reader, MaxRequestChars);
        }
        catch (InvalidOperationException ex)
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(new IpcResponse("", false, ex.Message, null), JsonDefaults.Options));
            return;
        }
        if (line is null) return;

        IpcResponse response;
        try
        {
            var request = JsonSerializer.Deserialize<IpcRequest>(line, JsonDefaults.Options);
            if (request is null)
            {
                response = new IpcResponse("", false, "empty request", null);
            }
            else
            {
                response = await HandleAsync(request);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "IPC handling failed");
            response = new IpcResponse("", false, ex.Message, null);
        }

        await writer.WriteLineAsync(JsonSerializer.Serialize(response, JsonDefaults.Options));
    }

    private async Task<IpcResponse> HandleAsync(IpcRequest req)
    {
        var now = DateTimeOffset.UtcNow;
        switch (req.Command)
        {
            case "ping":
                return Ok(req, new PingResult(_state.Version, _state.StartedUtc, _state.LastTickUtc, _state.Paused,
                    _store.CountJobs(), _state.Mode));

            case "list-jobs":
            {
                var summaries = _store.ListJobs()
                    .Select(j => new JobSummary(
                        j,
                        ScheduleDescriber.Describe(j.Schedule),
                        j.NextRunUtc?.ToLocalTime(),
                        j.LastStatus,
                        j.LastRunUtc?.ToLocalTime(),
                        _launcher.IsJobRunning(j.Id)))
                    .ToArray();
                return Ok(req, summaries);
            }

            case "save-job":
            {
                var job = req.Payload?.Deserialize<JobDefinition>(JsonDefaults.Options)
                          ?? throw new InvalidOperationException("missing job payload");
                if (string.IsNullOrWhiteSpace(job.Name)) throw new InvalidOperationException("job name is required");
                if (string.IsNullOrWhiteSpace(job.ExePath)) throw new InvalidOperationException("executable path is required");

                // ---- poka-yoke: refuse configs that can never run correctly ----
                if (!Path.IsPathRooted(job.ExePath))
                    throw new InvalidOperationException(
                        $"Program path must be ABSOLUTE — jobs run under the service account, whose PATH differs from your shell. Got: '{job.ExePath}'");
                if (!string.IsNullOrWhiteSpace(job.WorkingDirectory) && !Directory.Exists(job.WorkingDirectory))
                    throw new InvalidOperationException($"Working directory does not exist: '{job.WorkingDirectory}'");
                var duplicate = _store.ListJobs().Any(j =>
                    j.Id != job.Id && string.Equals(j.Name.Trim(), job.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                if (duplicate)
                    throw new InvalidOperationException($"A job named '{job.Name.Trim()}' already exists (names are unique, case-insensitive).");
                switch (job.Schedule)
                {
                    case IntervalSchedule { IntervalMinutes: < 1 } iv:
                        job.Schedule = iv with { IntervalMinutes = 1 };
                        break;
                    case WeeklySchedule { Days: [] }:
                        throw new InvalidOperationException("Weekly schedule must include at least one weekday.");
                }

                if (job.TimeoutSeconds <= 0) job.TimeoutSeconds = 3600;
                if (job.RetryAttempts < 0) job.RetryAttempts = 0;
                if (job.RetryDelaySeconds < 1) job.RetryDelaySeconds = 1;
                if (!Enum.IsDefined(job.InterruptedRun))
                    throw new InvalidOperationException("invalid interrupted-run policy");

                var previous = _store.GetJob(job.Id);
                var isNew = previous is null;
                job.Name = job.Name.Trim();
                job.CreatedUtc = previous?.CreatedUtc ?? now;
                job.LastRunUtc = previous?.LastRunUtc;
                job.LastStatus = previous?.LastStatus;
                // Never accept scheduling or journal state supplied by an IPC client.
                var scheduleChanged = previous is null || !Equals(previous.Schedule, job.Schedule);
                job.NextRunUtc = scheduleChanged ? null : previous!.NextRunUtc;
                if (scheduleChanged)
                {
                    // (Re)scheduling from scratch: anchor interval jobs to now and compute the first slot.
                    if (job.Schedule is IntervalSchedule { FirstRunUtc: null } interval)
                    {
                        job.Schedule = interval with { FirstRunUtc = now };
                    }
                    job.NextRunUtc = job.Schedule is OnceSchedule once && once.AtUtc <= now
                        ? now                                  // past Once: fire on next tick
                        : ScheduleEvaluator.GetNextRunUtc(job.Schedule, now);
                }
                _store.SaveJob(job);
                _log.LogInformation("Job '{Job}' saved (new={New}, next={Next})", job.Name, isNew, job.NextRunUtc);
                return Ok(req, job);
            }

            case "delete-job":
            {
                var payload = req.Payload?.Deserialize<DeleteJobPayload>(JsonDefaults.Options)
                              ?? throw new InvalidOperationException("missing payload");
                _store.DeleteJob(payload.JobId);
                return Ok(req, null);
            }

            case "set-enabled":
            {
                var payload = req.Payload?.Deserialize<SetEnabledPayload>(JsonDefaults.Options)
                              ?? throw new InvalidOperationException("missing payload");
                var job = _store.GetJob(payload.JobId) ?? throw new InvalidOperationException("job not found");
                _store.SetEnabled(job.Id, payload.Enabled);
                if (payload.Enabled && job.NextRunUtc is null)
                {
                    _store.SetNextRun(job.Id, ScheduleEvaluator.GetNextRunUtc(job.Schedule, now));
                }
                return Ok(req, null);
            }

            case "run-now":
            {
                var payload = req.Payload?.Deserialize<RunNowPayload>(JsonDefaults.Options)
                              ?? throw new InvalidOperationException("missing payload");
                var job = _store.GetJob(payload.JobId) ?? throw new InvalidOperationException("job not found");
                if (!_launcher.StartRun(job, now)) throw new InvalidOperationException("previous run is still active");
                return Ok(req, null);
            }

            case "get-runs":
            {
                var payload = req.Payload?.Deserialize<GetRunsPayload>(JsonDefaults.Options)
                              ?? throw new InvalidOperationException("missing payload");
                return Ok(req, _store.GetRuns(payload.JobId, Math.Clamp(payload.Limit, 1, 500)));
            }

            case "pause":
                _state.Paused = true;
                _store.SetState("paused", "1");
                _log.LogInformation("Scheduler paused via IPC");
                return Ok(req, null);

            case "resume":
                _state.Paused = false;
                _store.SetState("paused", "0");
                _log.LogInformation("Scheduler resumed via IPC");
                return Ok(req, null);

            case "get-events":
            {
                var payload = req.Payload?.Deserialize<GetEventsPayload>(JsonDefaults.Options)
                              ?? throw new InvalidOperationException("missing payload");
                return Ok(req, _store.GetEventsSince(payload.LastEventId, 50));
            }

            default:
                return new IpcResponse(req.Id, false, $"unknown command '{req.Command}'", null);
        }
    }

    private static IpcResponse Ok(IpcRequest req, object? data) => new(
        req.Id, true, null, data is null ? null : JsonSerializer.SerializeToElement(data, JsonDefaults.Options));

    private NamedPipeServerStream CreateServer()
    {
        if (_aclDecided && !_useCustomAcl)
        {
            return CreatePlainServer();
        }

        try
        {
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                PipeAccessRights.ReadWrite, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                PipeAccessRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null),
                PipeAccessRights.FullControl, AccessControlType.Allow));

            var server = NamedPipeServerStreamAcl.Create(
                IpcConstants.PipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,
                inBufferSize: 0,
                outBufferSize: 0,
                security);
            _aclDecided = true;
            _useCustomAcl = true;
            return server;
        }
        catch (UnauthorizedAccessException ex) when (!_aclDecided)
        {
            // Restricted token (sandboxed console, hardened setup) rejected the custom SD.
            // Latch the decision: from now on every instance uses default pipe security,
            // because mixing security descriptors on one pipe name causes ACCESS_DENIED.
            _aclDecided = true;
            _useCustomAcl = false;
            _log.LogWarning(ex, "Pipe ACL rejected; latching default pipe security for all future instances");
            return CreatePlainServer();
        }
    }

    private NamedPipeServerStream CreatePlainServer()
    {
        return new NamedPipeServerStream(
            IpcConstants.PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
    }
}
