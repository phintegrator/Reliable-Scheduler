# Native WinForms client

The supported Windows client combines the C# WinForms interface and the Rust execution service. The UI controls the worker through a local named pipe, while schedules, queued runs, retries, recovery and captured attempts are owned by Rust.

From the repository root, launch with `agent/Launch.cmd` or `desktop/Launch.cmd`. For automatic service startup after reboot, use `desktop/Install.cmd` or the Rust installer in administrator PowerShell with `-LocalOnly`. To produce the self-contained Windows package, run `agent/scripts/package.ps1`. The package contains `ReliableScheduler.Tray.exe` and `reliable-scheduler-agent.exe` under `agent/dist/ReliableSchedulerClient`.

The dashboard refreshes every two seconds. Run now opens live-updating history and double-clicking history opens captured attempt details. The tray menu provides worker start/stop, pause/resume, diagnostics and legacy import. The worker remains running when the UI closes.

Run the cross-language smoke test from the repository root after building the agent:

```powershell
dotnet run --project desktop/tests/ReliableScheduler.ClientSmoke -c Release -- agent/target/release/reliable-scheduler-agent.exe
```

An optional second argument selects a legacy database for read-only import testing. Imported jobs are disabled for review. Missing program or working-directory paths are flagged so the operator can repair them before enabling. Historical records stay in the original database.

## Historical C# service reference

The following sections describe the original C# scheduling engine retained for migration and historical maintenance. Current installations use the Rust worker and the WinForms UI. See [current desktop operations](../docs/desktop.md) for the active architecture.

See the [desktop scheduler guide](../docs/desktop.md), [IPC reference](../docs/desktop-ipc.md), and [operations guide](../docs/operations.md) for detailed repository documentation.

A trustworthy replacement for Windows Task Scheduler. A Windows Service owns the scheduling
engine and a durable journal; a tray app gives you eyes on everything. The GUI can never be
the reason a job didn't run.

## Why not just Task Scheduler?

Task Scheduler loses runs silently (sleep, battery condition, corrupted task state), has no
retry semantics, and hides failures behind cryptic exit codes with history disabled by default.
ReliableScheduler is built around the failure cases:

| Problem | What ReliableScheduler does |
|---|---|
| Run missed while asleep / machine off | Durable journal + catch-up: on boot/wake the missed slot runs once (per-job policy `RunOnce`) or is visibly skipped (`Skip`) |
| Service/process crash | Journal reconciliation marks half-finished runs `Interrupted`; crash restart via service recovery options |
| Job fails transiently | Per-job retries with delay, all attempts journaled against the same scheduled slot |
| Job hangs | Hard timeout kills the whole process tree, run marked `Timeout` |
| Silent failures | Every run journaled (status, exit code, duration, stdout/stderr file); failures raise events the tray surfaces as notifications |
| Sleep mid-run | Power request keeps the machine awake while any job runs |
| Cryptic state | Dashboard shows next run / last result per job; pause state persists across restarts |

Scheduled slots are deduplicated against the journal. External side effects still need
job-level duplicate protection if a process crashes after doing work but before reporting success.

## Components

- `src/ReliableScheduler.Service` — Windows Service: tick loop (15 s), SQLite journal (WAL),
  process launcher with retries/timeouts, startup reconciliation, named-pipe IPC server.
- `src/ReliableScheduler.Tray` — tray app: dashboard (add/edit/delete/run-now/enable), per-job
  run history with log viewer, failure balloon notifications, pause/resume, autostart toggle.
- `src/ReliableScheduler.Core` — shared models, schedule evaluator, IPC contracts.
- `scripts/` — install/uninstall (PowerShell, run elevated).

## Install

Double-click **`Install.cmd`** in the project folder. Windows will request administrator access. The installer builds the apps, registers and starts the Windows service, and verifies that it is running with delayed automatic startup. The service starts after each Windows restart, before sign-in, and Windows restarts it after a crash. The dashboard is added to the Start menu and opens at sign-in for the installing user. Double-click **`Launch.cmd`** to open the dashboard; it also starts the service when needed. You can run `Launch.cmd` directly from a source checkout without installing it.

For a command-line install:

```powershell
./scripts/install.ps1
```

This publishes both apps to `%ProgramData%\ReliableScheduler\app`, creates the
`ReliableScheduler` service (delayed auto-start, restart on crash), starts it, and registers
the tray app in your Run key. `.\scripts\uninstall.ps1 [-PurgeData]` unregisters the service and tray autostart. The optional flag deletes the journal and logs.

### Windows Server 2016

Windows Server 2016 x64 is supported. On a build PC with the .NET 10 SDK, run `./scripts/package.ps1`, then copy `dist/ReliableScheduler` to the server and run `Install.cmd` there. This package is self-contained: the server needs neither the .NET SDK nor a separately installed .NET runtime. The service starts automatically after reboot.

On **Server with Desktop Experience**, the installer also installs the local tray dashboard. On **Server Core**, it automatically installs the service only, because Server Core has no desktop shell. Run `Install.cmd` from an elevated command prompt on Server Core; `Install.cmd -ServiceOnly` also selects service-only mode explicitly. To check it, use `Get-Service ReliableScheduler` in PowerShell or `./scripts/send-ipc.ps1 -Json '{"id":"1","command":"ping"}'` from the package folder. A source checkout can still be installed directly with `Install.cmd` when the SDK is available.

## Development / testing without installing

The service runs as a console app when launched directly (no admin needed):

```powershell
dotnet run --project src\ReliableScheduler.Service     # console mode
dotnet run --project src\ReliableScheduler.Tray        # tray + dashboard
```

Journal and logs always live in `%ProgramData%\ReliableScheduler\` regardless of mode.

## Mistake-proofing (poka-yoke)

Configs that could never run correctly are refused; risky ones are confirmed before they cost a run.

**Refused by the service (`save-job`):**
- Duplicate job names (unique, case-insensitive)
- Relative program paths — jobs run under the service account, whose `PATH` differs from your shell; bare names like `powershell.exe` resolve differently there and would fail
- Working directories that don't exist
- Weekly schedules with zero weekdays; intervals below 1 minute are clamped to 1

**Caught by the editor before saving:**
- Relative program path, missing working directory (hard blocks)
- Missing program file (warns: runs will journal as FAILED until it appears)
- Unbalanced double quotes in arguments
- The PowerShell `-File '<path>'` single-quote trap (single quotes are passed literally and break the call)
- `Once` schedules in the past (warns it will run immediately on save)
- Deleting a job warns if it is running right now and when its next run was due

**Engine-side containment:**
- Overlapping runs are refused and recorded as `Skipped` (no runaway pile-ups)
- Catch-up checks the journal for prior slot reservations; a crash can still leave external command effects uncertain
- stdout/stderr capture is bounded (~10 MB per stream) so a chatty job can't exhaust service memory
- IPC requests are size-capped (1 MB line limit)
- Numeric fields are range-clamped; every persisted run carries status, exit code, duration and log path

## Interrupted runs and crash recovery

Each job has an **Interrupted** policy in the editor. **Require review** (default) records the interrupted run and leaves it for inspection. **Retry after restart** makes one new attempt when the service restarts; a second interruption of the same slot requires review. **Skip interrupted run** records the interruption without retrying. Use retry only when the job can safely run again after a crash, because the previous process may have completed external work before its result was journaled.

Scheduled run reservation and next-run advancement are committed in one SQLite transaction. This prevents a crash between those two writes from leaving the journal and schedule cursor out of sync. The repeatable recovery checks are in `tests/ReliableScheduler.ReliabilityTests`; run them with `dotnet run --project tests/ReliableScheduler.ReliabilityTests -c Release`. These checks do not replace real sleep, power-loss, and reboot testing on an installed service.

## Job schedules

- **Once** — fixed date/time (UTC internally, shown local).
- **Interval** — every N minutes, anchored to the first run.
- **Daily** — local wall-clock time, DST-safe (spring-forward gaps shift forward, fall-back
  ambiguities fire at the first occurrence).
- **Weekly** — weekday set + local time.

Reliability settings per job: timeout seconds (tree-kill), retry attempts + delay, catch-up
policy (`RunOnce` / `Skip`, Skip = slots missed by more than 60 s are skipped with a journal row).

Jobs run as the service account (LocalSystem, session 0): ideal for scripts, backups and CLI
tools. Interactive GUI apps won't show a desktop — per-job "run as logged-in user" is future work.
Also future: waking a sleeping machine (catch-up after wake is handled today).

## Where things live

| What | Where |
|---|---|
| Journal DB | `%ProgramData%\ReliableScheduler\scheduler.db` |
| Service log | `%ProgramData%\ReliableScheduler\logs\service-yyyyMMdd.log` |
| Job run logs | `%ProgramData%\ReliableScheduler\logs\<jobId>\<timestamp>-<attempt>.log` |
| Tray preferences | `HKCU\Software\ReliableScheduler` + Run key |

## Useful commands

```powershell
sc query ReliableScheduler        # service state
sc stop / start ReliableScheduler
Get-Content "$env:ProgramData\ReliableScheduler\logs\service-$(Get-Date -Format yyyyMMdd).log" -Tail 50
```

## IPC (for scripting the scheduler)

Named pipe `ReliableScheduler`, one JSON line in, one JSON line out:

```json
{"id":"1","command":"list-jobs"}
{"id":"2","command":"run-now","payload":{"JobId":"..."}}
{"id":"3","command":"pause"} / {"command":"resume"}
{"id":"4","command":"get-runs","payload":{"JobId":"...","Limit":50}}
{"id":"5","command":"get-events","payload":{"LastEventId":0}}
```

Commands: `ping`, `list-jobs`, `save-job`, `delete-job`, `set-enabled`, `run-now`, `get-runs`,
`pause`, `resume`, `get-events`.

## Python sample

`samples/python-heartbeat.py` prints the local timestamp, host name, and process ID.
Its stdout is captured in the job's History log. The sample uses only Python's
standard library.

To create the job in the dashboard, choose **Add job**, select **Interval**, set
**Every** to **3 minutes**, choose the absolute path to `python.exe` as **Program**,
and put the quoted absolute path to `samples/python-heartbeat.py` in **Arguments**.
Set **Working dir** to the `samples` folder. The first run can be set to three
minutes from now. Python must be installed on the machine running the service.
