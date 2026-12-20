# Desktop scheduler

The native WinForms client is built with .NET 10 and controls the Rust scheduling worker over a local named pipe. The worker can run as a Windows service or standalone current-user process. It schedules local jobs using a persistent SQLite journal, independently of the UI and Cadence.

![Desktop scheduling flow](diagrams/desktop-run.svg)

## Client interface and shortcuts

The WinForms tray application uses a shared Fluent-inspired visual theme: a neutral page background, rounded white cards, flat primary/outline/danger buttons, consistent Segoe UI typography, status pills, modernized data grids with alternate rows, and high-DPI scaling.

- The dashboard shows four metric tiles (jobs, active runs, needs review, next run), groups job actions, and provides live search plus All/Enabled/Needs attention/Disabled filters. Empty states explain whether the scheduler is offline, has no jobs, or has no filter matches.
- Action confirmations appear as inline notices in the footer instead of modal success dialogs. Destructive delete still asks for confirmation. Error conditions remain modal or inline in the relevant dialog.
- Keyboard shortcuts on the dashboard: `F5` refresh, `Ctrl+N` add job, `Ctrl+E` edit selected, `Ctrl+R` run selected now, `Ctrl+H` open history, `Ctrl+F` focus the filter box, `Esc` clear/leave the filter, and `Enter` on the grid edits the selected job. Run history supports `Enter`/double-click for details and `F5` to refresh.
- The job editor shows live validation guidance next to the Save/Cancel footer and styles each section as a flat card group. The Cadence setup dialog includes a Show key toggle, input placeholders, explicit status states, a Close button, and a confirmation warning when a non-loopback URL uses unencrypted HTTP.
- Run details show a status-coloured header, attempt summary, read-only monospace log card with a Copy logs action, and an accessible Close button.
- The tray context menu labels Start/Stop according to standalone worker versus Windows service mode, prevents overlapping status polls, and truncates status text safely. SQLite busy or disk failures while finalizing a run are logged and retried without killing the scheduler loop.

## Schedule model

| Schedule | IPC discriminator | Fields | Behavior |
| --- | --- | --- | --- |
| Once | once | atUtc | One fixed UTC slot; a past date is handled according to the missed-slot policy |
| Interval | interval | intervalMinutes, firstRunUtc | Repeating elapsed-minute slots anchored to the first run; minimum one minute |
| Daily | daily | localTime | Host-local wall-clock time each day |
| Weekly | weekly | localTime, days | Host-local wall-clock time on selected weekdays |

The Rust evaluator derives daily and weekly slots from the operating system's local timezone. It advances nonexistent daylight-saving times to the next valid wall-clock time and selects the earlier occurrence of ambiguous times. The editor and save endpoint reject an empty weekly weekday list.

## Job settings

| Setting | Default / behavior |
| --- | --- |
| Name | Required, case-insensitive unique on save |
| Enabled | True |
| Schedule | Interval, 60 minutes |
| ExePath | Existing absolute executable path required |
| Arguments | Empty string; passed to the process launcher |
| WorkingDirectory | Empty (program's parent) or an existing absolute directory |
| TimeoutSeconds | 3600; range 1–86400 seconds |
| RetryAttempts | 0 additional attempts; range 0–10 |
| RetryDelaySeconds | 60; range 0–86400 seconds |
| CatchUp | RunOnce |
| InterruptedRun | RequireReview |

The Rust worker owns due state and execution history. Resaving a changed schedule recalculates the next slot. Manual runs use the current time as their scheduled time and can execute disabled jobs or run during pause. The durable queue prevents duplicate active work for the same job.

## Automatic scheduling

The worker records a heartbeat approximately once per second, including while paused, and evaluates enabled jobs. A due job is handled as follows.

- An already recorded slot advances to the next future slot.
- A job with a previous active run receives a Skipped row with the reason, and advances.
- CatchUp Skip records the overdue slot as Skipped when it is more than 60 seconds late.
- An eligible job reserves a queued row and advances to the next slot in a SQLite transaction before execution.

RunOnce materializes the stored due slot once and advances directly to the next future slot, even when multiple intervals elapsed. The persisted pause state holds scheduled work across restart. Manual runs and previously queued retries remain available. Up to four local jobs execute concurrently. A run snapshots its definition on queueing, so editing a job affects future reservations instead of changing an existing attempt.

## Execution and history

The Rust process launcher runs the configured executable and arguments, captures stdout and stderr, and applies process-tree containment and a timeout. Exit 0 is Success; nonzero exit or process launch error is Failed. Each attempt is recorded separately, and retry delays are persisted in the journal before waiting.

The worker records available stdout and stderr at attempt completion, with each stream limited to 20,000 bytes. The WinForms run history refreshes every two seconds and exposes recorded attempt output, timestamps and exit code via Enter or double-click in a copyable detail dialog. The tray menu opens diagnostic logs from the Rust service or standalone state directory.

The service attempts a Windows execution-state request while jobs are active. It does not wake a sleeping host to run a job at the scheduled instant.

## Interruption recovery

On startup, the Rust worker restores the persisted pause flag and reconciles unfinished Running rows and unhandled Interrupted rows. The original run remains Interrupted.

![Interruption policy flow](diagrams/local-recovery.svg)

| Policy | Behavior |
| --- | --- |
| RequireReview | Preserve the interrupted record and record that review is required |
| RetryOnRestart | Queue one new Recovery run for an enabled job when scheduling is unpaused and the recovery count is zero; interruption of that recovery run requires review |
| Skip | Preserve the interrupted record and record the policy decision |

An interrupted retry may be unsafe if the earlier process completed external work before the service recorded the result. See the [animated recovery walkthrough](diagrams/local-recovery-animation.svg) and [Reliability and security](reliability-security.md).

## Deployment and packaging

From the desktop directory:

```powershell
.\Install.cmd
.\Launch.cmd
```

For a machine with no desktop shell, pass `-ServiceOnly` to the installer. On Server Core the installer selects service-only mode automatically.

To make a self-contained Windows x64 distribution, run:

```powershell
.\scripts\package.ps1
```

The default output is `agent/dist/ReliableSchedulerClient`. The package contains the Rust service and native C# WinForms executable, installer, launcher, diagnostics scripts and README. The PowerShell package script accepts `-OutputDir` to select a different destination.

The service is named ReliableSchedulerAgent and runs as LocalService with a dedicated service SID. The installed desktop UI uses an elevated administrator connection to the service pipe. Scheduled interactive GUI applications are not supported in the service session.

For standalone mode, open `agent/Launch.cmd` from the repository root or double-click the packaged WinForms executable beside its Rust agent. The UI starts a current-user local worker when no installed service is selected. Standalone and installed modes use different journal directories. To enable optional Cadence monitoring and web claims, configure the installed Rust service with the workspace execution key as described in [client configuration](client-configuration.md).

## Legacy migration

The previous C# scheduler journal is `%ProgramData%\ReliableScheduler\scheduler.db`. The tray menu imports legacy job definitions as disabled jobs for review. Duplicate or structurally invalid definitions are skipped with a reason. Definitions whose program or working directory has become unavailable are imported disabled and marked Needs review. Fix their paths in the editor before enabling or running them. Historical execution rows and logs remain in the original database. Stop the old worker before enabling overlapping migrated jobs.

## Source and protocol

- [Rust local worker](../agent/src/local.rs)
- [Rust process launcher](../agent/src/execution.rs)
- [Rust named-pipe server](../agent/src/ipc.rs)
- [Native WinForms client](../desktop/src/ReliableScheduler.Tray/)
- [IPC reference](desktop-ipc.md)
