using System.IO.Pipes;
using System.Text.Json;
using ReliableScheduler.Core;

namespace ReliableScheduler.Tray;

/// <summary>Synchronous named-pipe client; UI code wraps calls in Task.Run. One request per connection.</summary>
public sealed class IpcClient
{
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

    public void RunNow(Guid id) => Exchange<object>("run-now", new RunNowPayload(id));

    public RunRecord[] GetRuns(Guid jobId, int limit) =>
        Exchange<RunRecord[]>("get-runs", new GetRunsPayload(jobId, limit)) ?? Array.Empty<RunRecord>();

    public void SetPaused(bool paused) => Exchange<object>(paused ? "pause" : "resume", null);

    public EventRecord[] GetEvents(long lastEventId) =>
        Exchange<EventRecord[]>("get-events", new GetEventsPayload(lastEventId)) ?? Array.Empty<EventRecord>();

    private T? Exchange<T>(string command, object? payload, int connectTimeoutMs = 3000)
    {
        using var pipe = new NamedPipeClientStream(".", IpcConstants.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            pipe.Connect(connectTimeoutMs);
        }
        catch (TimeoutException)
        {
            throw new IpcException("Scheduler service is not responding. Is the 'ReliableScheduler' service installed and started?");
        }

        var request = new IpcRequest(NextId(), command,
            payload is null ? null : JsonSerializer.SerializeToElement(payload, JsonDefaults.Options));

        // Write request, then read response on the same stream.
        var line = JsonSerializer.Serialize(request, JsonDefaults.Options);
        var bytes = System.Text.Encoding.UTF8.GetBytes(line + "\n");
        pipe.Write(bytes, 0, bytes.Length);
        pipe.Flush();

        var responseBytes = ReadLine(pipe);
        if (responseBytes.Count == 0) throw new IpcException("scheduler closed the connection unexpectedly");
        var responseText = System.Text.Encoding.UTF8.GetString(responseBytes.ToArray());
        var response = JsonSerializer.Deserialize<IpcResponse>(responseText, JsonDefaults.Options)
                       ?? throw new IpcException("unparseable response from scheduler");
        if (!response.Ok) throw new IpcException(response.Error ?? "scheduler reported an unknown error");

        if (response.Data is { } data && data.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            return data.Deserialize<T>(JsonDefaults.Options);
        }
        return default;
    }

    private static List<byte> ReadLine(NamedPipeClientStream pipe)
    {
        var buffer = new List<byte>(256);
        var single = new byte[1];
        while (true)
        {
            var n = pipe.Read(single, 0, 1);
            if (n == 0) break; // end of stream
            if (single[0] == (byte)'\n') break;
            buffer.Add(single[0]);
            if (buffer.Count > 8 * 1024 * 1024) throw new IpcException("response too large");
        }
        return buffer;
    }
}
