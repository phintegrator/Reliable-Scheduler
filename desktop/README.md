# Native WinForms client

The supported Windows client combines the C# WinForms interface and the Rust execution service. The UI controls the worker through a local named pipe, while schedules, queued runs, retries, recovery and captured attempts are owned by Rust.

From the repository root, launch with `agent/Launch.cmd` or `desktop/Launch.cmd`. For automatic service startup after reboot, use `desktop/Install.cmd` or the Rust installer in administrator PowerShell with `-LocalOnly`. To produce the self-contained Windows package, run `agent/scripts/package.ps1`. The package contains `ReliableScheduler.Tray.exe` and `reliable-scheduler-agent.exe` under `agent/dist/ReliableSchedulerClient`.

The dashboard uses a modern Fluent-style theme with rounded card metric tiles, live search and state filters, inline action notices, keyboard shortcuts (F5 refresh, Ctrl+N add, Ctrl+E edit, Ctrl+R run, Ctrl+H history, Ctrl+F filter, Enter edit), and flat themed dialogs. Run now opens live-updating history; Enter or double-click opens copyable attempt details. Cadence setup provides a Show key toggle and warns before sending the agent key over non-loopback HTTP. The tray menu provides adaptive worker/service start/stop, pause/resume, diagnostics and legacy import, prevents overlapping status polls, and the worker remains running when the UI closes.

Run the cross-language smoke test from the repository root after building the agent:

```powershell
dotnet run --project desktop/tests/ReliableScheduler.ClientSmoke -c Release -- agent/target/release/reliable-scheduler-agent.exe
```

An optional second argument selects a legacy database for read-only import testing. Imported jobs are disabled for review. Missing program or working-directory paths are flagged so the operator can repair them before enabling. Historical records stay in the original database.

## Job editor and monitoring

The editor accepts an absolute executable path, Windows arguments, an optional existing working directory and one of Once, Interval, Daily or Weekly schedules. Configure a timeout, retries, retry delay, missed-slot handling and interrupted-run policy. The Rust service validates paths and schedule limits on save.

Select Run now to durably queue a test execution and open History. Double-click an activity row to inspect attempt timestamps, exit codes and captured stdout/stderr. Imported definitions with inaccessible program or working-directory paths are marked Needs review. Fix their configuration before enabling or running them.

For example, use the absolute path to the installed Python executable as Program, a quoted absolute path to desktop/samples/python-heartbeat.py as Arguments, and the existing samples directory as Working directory. Choose Interval and three minutes. The sample uses the Python standard library.

## Service mode and standalone mode

Installed mode uses the ReliableSchedulerAgent service, the LocalService account with its service SID, and the private ProgramData/ReliableSchedulerAgent directory. The client requests administrator access to the installed local pipe. Windows SCM is configured for delayed automatic start and crash restart. Standalone mode starts a current-user Rust worker with the separate LocalAppData/ReliableSchedulerAgent/local journal. Closing the client in either mode leaves execution running.

Service-only installation is available through agent/scripts/install.ps1 -LocalOnly -ServiceOnly. See the [client configuration guide](../docs/client-configuration.md) for the installation and validation procedure.

## Legacy migration

The previous C# scheduling engine is retained in src/ReliableScheduler.Service for migration and historical maintenance; it is outside the active desktop solution. Its service and pipe were named ReliableScheduler. Its database ProgramData/ReliableScheduler/scheduler.db and separate run logs are preserved.

In the current tray menu, choose Import legacy jobs and select that database. Imported definitions are disabled. Review paths and schedules, stop any old scheduler before enabling overlapping definitions, and preserve the original database for historical results. The current source entry points install and launch the Rust worker. Earlier C# service-specific scripts and reliability tests remain available for explicitly selected historical maintenance.

## Further reading

- [Desktop scheduler](../docs/desktop.md)
- [Client installation and configuration](../docs/client-configuration.md)
- [Named-pipe IPC](../docs/desktop-ipc.md)
- [Operations and troubleshooting](../docs/operations.md)
- [Reliability and security](../docs/reliability-security.md)
- [Development and testing](../docs/development.md)
