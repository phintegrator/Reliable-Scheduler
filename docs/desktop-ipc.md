# Windows named-pipe IPC

The desktop tray and scripts communicate with the service through a named pipe, ReliableSchedulerAgent (or a current-user standalone pipe). The server accepts one UTF-8 JSON line and returns one JSON line per connection. The shared JSON configuration uses web/camel-case defaults. The protocol's request size is capped at one MiB in the server.

## Request and response

```json
{"id":"request-1","command":"ping"}
```

The response has this envelope (data shown illustratively):

```json
{
  "id": "request-1",
  "ok": true,
  "error": null,
  "data": {
    "version": "Rust 0.1.0",
    "startedUtc": "2026-01-01T00:00:00+00:00",
    "lastTickUtc": "2026-01-01T00:00:15+00:00",
    "paused": false,
    "jobCount": 0,
    "mode": "Service",
    "reportStatus": "local only",
    "pendingReports": 0
  }
}
```

When ok is false, inspect error. Data can be null. Numeric enum values are serialized in IPC, while the journal stores status and policy names as text.

## Commands

| Command | Payload | Success data |
| --- | --- | --- |
| ping | None | Version, startup/latest tick, pause state, job count, mode, reporting status and pending reports; rejects stale heartbeat |
| list-jobs | None | Job summaries including schedule text, local next/last run, current/last status, runningNow and validationError |
| save-job | JobDefinition | Saved job including service-generated schedule state |
| delete-job | jobId | null |
| set-enabled | jobId, enabled | null |
| run-now | jobId | runId; durably queues manual work if no active run |
| get-runs | jobId, limit | RunRecord array; limit clamped to 1–200; retryAtUtc and trigger when applicable |
| get-attempts | runId | Attempt records including captured stdout and stderr |
| import-legacy | path | added, skipped and issues; definitions imported disabled |
| stop-worker | None | Standalone worker shutdown request |
| pause | None | null; persists pause flag |
| resume | None | null; clears pause flag |
| get-events | lastEventId | Up to 50 subsequent events |

Use GUIDs for desktop job IDs. Job definition payload fields and constraints are in [Desktop scheduler](desktop.md#job-settings).

## Save job example

```json
{
  "id": "save-example",
  "command": "save-job",
  "payload": {
    "id": "50b5498d-47e1-44f1-abb7-40f11655723a",
    "name": "Example heartbeat",
    "enabled": false,
    "schedule": {
      "$type": "interval",
      "intervalMinutes": 5
    },
    "exePath": "C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe",
    "arguments": "-NoProfile -Command \"Write-Output 'heartbeat'\"",
    "workingDirectory": "C:\\Windows",
    "timeoutSeconds": 10,
    "retryAttempts": 0,
    "retryDelaySeconds": 1,
    "catchUp": 0,
    "interruptedRun": 0
  }
}
```

The example is disabled so it can be tested manually before enabling the recurring schedule. Adjust program and directory to the host.

Schedule variants:

```json
{"$type":"once","atUtc":"2030-01-01T00:00:00Z"}
```

```json
{"$type":"daily","localTime":"09:00:00"}
```

```json
{"$type":"weekly","localTime":"09:00:00","days":[1,2,3,4,5]}
```

Weekly days follow .NET DayOfWeek numbering (Sunday 0 through Saturday 6).

## Enum values

| Run status | Value |
| --- | --- |
| Running | 0 |
| Success | 1 |
| Failed | 2 |
| Timeout | 3 |
| Interrupted | 4 |
| Skipped | 5 |
| Queued | 6 |
| RetryWaiting | 7 |

CatchUpPolicy values are RunOnce (0) and Skip (1). InterruptedRunPolicy values are RequireReview (0), RetryOnRestart (1) and Skip (2).

## PowerShell usage

From the repository root:

```powershell
.\desktop\scripts\send-ipc.ps1 -Json '{"id":"1","command":"ping"}'
.\desktop\scripts\send-ipc.ps1 -Json '{"id":"2","command":"list-jobs"}'
```

For job history, use the job ID from list-jobs:

```powershell
$request = @{ id = '3'; command = 'get-runs'; payload = @{ jobId = '<job-guid>'; limit = 20 } }
.\desktop\scripts\send-ipc.ps1 -Json ($request | ConvertTo-Json -Compress)
```

The helper defaults to a 3000 ms connection timeout. It prints the raw response line. To query the default standalone worker from the same Windows account, pass its pipe name explicitly:

```powershell
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
.\desktop\scripts\send-ipc.ps1 -PipeName "ReliableSchedulerAgent-$sid" -Json '{"id":"local","command":"ping"}'
```

The WinForms client uses a 20-second response timeout and checks the response ID. The Rust server gives each connection up to 15 seconds to complete its request. A manual `run-now` operation returns the reserved run ID; poll `get-runs` and use `get-attempts` for the recorded details. The `runningNow` flag indicates queued, running or retry-waiting work, so the UI prevents duplicate manual dispatch and deletion of jobs with active work.

## Security boundary

The service pipe grants access to administrators, SYSTEM and the ReliableSchedulerAgent service SID. Standalone access is restricted to the pipe owner, administrators and SYSTEM. Remote pipe clients are rejected, and each connection accepts a single bounded request with a timeout. IPC callers have authority to submit executable jobs; they must be trusted.

Implementation references: [Rust IPC server](../agent/src/ipc.rs), [C# IPC client](../desktop/src/ReliableScheduler.Tray/IpcClient.cs), [Ipc.cs](../desktop/src/ReliableScheduler.Core/Ipc.cs) and [Models.cs](../desktop/src/ReliableScheduler.Core/Models.cs).
