using System.Text.Json;

namespace ReliableScheduler.Core;

/// <summary>Line-delimited JSON over the named pipe. One request/response pair per connection.</summary>
public record IpcRequest(string Id, string Command, JsonElement? Payload);

public record IpcResponse(string Id, bool Ok, string? Error, JsonElement? Data);

public record PingResult(
    string Version,
    DateTimeOffset StartedUtc,
    DateTimeOffset? LastTickUtc,
    bool Paused,
    int JobCount,
    string Mode,
    string? ReportStatus = null,
    long PendingReports = 0);

public record JobSummary(
    JobDefinition Job,
    string ScheduleText,
    DateTimeOffset? NextRunLocal,
    RunStatus? LastStatus,
    DateTimeOffset? LastRunLocal,
    bool RunningNow,
    string? ValidationError = null);

public record DeleteJobPayload(Guid JobId);

public record SetEnabledPayload(Guid JobId, bool Enabled);

public record RunNowPayload(Guid JobId);
public record RunNowResult(Guid RunId);

public record GetRunsPayload(Guid JobId, int Limit);

public record GetEventsPayload(long LastEventId);

public record SetPausedPayload(bool Paused);
