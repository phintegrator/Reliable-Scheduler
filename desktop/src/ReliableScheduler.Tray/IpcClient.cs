using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using ReliableScheduler.Core;

namespace ReliableScheduler.Tray;

/// <summary>Synchronous named-pipe client; UI code wraps calls in Task.Run. One request per connection.</summary>
public sealed class IpcClient
{
    private readonly string _pipeName;

    public IpcClient(string? pipeName = null) => _pipeName = pipeName ?? ClientRuntime.PipeName;
    public sealed class IpcException : Exception
    {
        public IpcException(string message) : base(message) { }
    }

    private static string NextId() => Guid.NewGuid().ToString("N");

    public PingResult Ping() => Exchange<PingResult>("ping", null) ?? throw new IpcException("scheduler returned no status");

    public JobSummary[] ListJobs() => Exchange<JobSummary[]>("list-jobs", null) ?? Array.Empty<JobSummary>();

    public JobDefinition SaveJob(JobDefinition job) =>
        Exchange<JobDefinition>("save-job", job) ?? throw new IpcException("service returned no job");

    public void DeleteJob(Guid id) => Exchange<object>("delete-job", new DeleteJobPayload(id));

    public void SetEnabled(Guid id, bool enabled) => Exchange<object>("set-enabled", new SetEnabledPayload(id, enabled));

    public Guid RunNow(Guid id) => Exchange<RunNowResult>("run-now", new RunNowPayload(id))?.RunId ?? throw new IpcException("No run ID returned");
    public void StopStandaloneWorker() => Exchange<object>("stop-worker", null);

    public RunRecord[] GetRuns(Guid jobId, int limit) =>
        Exchange<RunRecord[]>("get-runs", new GetRunsPayload(jobId, limit)) ?? Array.Empty<RunRecord>();

    public void SetPaused(bool paused) => Exchange<object>(paused ? "pause" : "resume", null);

    public RunAttempt[] GetAttempts(Guid runId) => Exchange<RunAttempt[]>("get-attempts", new { runId }) ?? [];
    public ImportResult ImportLegacy(string path) => Exchange<ImportResult>("import-legacy", new { path }) ?? throw new IpcException("No import result");

    public EventRecord[] GetEvents(long lastEventId) =>
        Exchange<EventRecord[]>("get-events", new GetEventsPayload(lastEventId)) ?? Array.Empty<EventRecord>();

    private T? Exchange<T>(string command, object? payload, int connectTimeoutMs = 3000)
    {
        using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            pipe.Connect(connectTimeoutMs);
        }
        catch (TimeoutException)
        {
            throw new IpcException("Rust scheduler is not responding. Check the ReliableSchedulerAgent service or the standalone worker.");
        }

        var request = new IpcRequest(NextId(), command,
            payload is null ? null : JsonSerializer.SerializeToElement(payload, JsonDefaults.Options));

        // Write request, then read response on the same stream.
        var line = JsonSerializer.Serialize(request, JsonDefaults.Options);
        var bytes = System.Text.Encoding.UTF8.GetBytes(line + "\n");
        pipe.Write(bytes, 0, bytes.Length);
        pipe.Flush();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var responseBytes = ReadLineAsync(pipe, timeout.Token).GetAwaiter().GetResult();
        if (responseBytes.Count == 0) throw new IpcException("scheduler closed the connection unexpectedly");
        var responseText = System.Text.Encoding.UTF8.GetString(responseBytes.ToArray());
        var response = JsonSerializer.Deserialize<IpcResponse>(responseText, JsonDefaults.Options)
                       ?? throw new IpcException("unparseable response from scheduler");
        if (response.Id != request.Id) throw new IpcException("Scheduler response ID did not match the request");
        if (!response.Ok) throw new IpcException(response.Error ?? "scheduler reported an unknown error");

        if (response.Data is { } data && data.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            return data.Deserialize<T>(JsonDefaults.Options);
        }
        return default;
    }

    private static async Task<List<byte>> ReadLineAsync(NamedPipeClientStream pipe, CancellationToken cancellation)
    {
        var buffer = new List<byte>(256);
        var chunk = new byte[8192];
        while (true)
        {
            var n = await pipe.ReadAsync(chunk.AsMemory(), cancellation).ConfigureAwait(false);
            if (n == 0) return buffer;
            for (var i = 0; i < n; i++)
            {
                if (chunk[i] == (byte)'\n') return buffer;
                buffer.Add(chunk[i]);
            }
            if (buffer.Count > 8 * 1024 * 1024) throw new IpcException("Response too large");
        }
    }
}
