# ReliableScheduler Rust agent

See the [web and agent guide](../docs/web-agent.md), [agent protocol](../docs/http-api.md#agent-protocol), and [development guide](../docs/development.md).

The Rust agent owns durable local schedules, a SQLite queue, retries, interruption recovery and actual process execution. When connected, it also polls Cadence for web-managed jobs and reports results and alerts.

The active Cargo build contains only the Rust worker. The earlier egui prototype is archived under `legacy/` for reference. The packaged client uses the C# WinForms project under `desktop/`.

## Native client console

From the repository root, open the native C# WinForms client:

```powershell
.\agent\Launch.cmd
```

The client connects to the installed Rust Windows service when available. Otherwise, it starts the standalone Rust worker for the current user. For automatic startup after a Windows restart, install the service using `agent/scripts/install.ps1 -LocalOnly` or configure a connected service as described below.

- **Jobs** shows enabled schedules, the next due time, pending or running work, and failures or invalid paths that need attention. Select a job and open History for its activity.
- **Add job / Edit job** validates required fields, schedule dates and times, program paths, working directories and reliability settings. Select **Run now** after saving to queue an actual execution.
- **History** automatically refreshes as a queued run starts, waits for retry or finishes. Double-click a row to view attempt timestamps, exit code, stdout and stderr. Output is captured when each attempt ends.
- The tray menu exposes worker controls, pause/resume, diagnostic logs and legacy import. Stop requires confirmation because active commands can be interrupted.
- The dashboard shows worker heartbeat and scheduling pause state. A paused schedule still permits manual runs and retries.

## Install as a Windows service

For local-only scheduling, open PowerShell as administrator and run from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -LocalOnly
```

For connected scheduling and local outcome reporting, create an **Agent execution** key in the target workspace and run:

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -Url 'http://localhost:3000'
```

Paste the key at the hidden prompt. The installer registers ReliableSchedulerAgent for delayed automatic startup, sets crash recovery, and stores configuration under ProgramData. Use the reachable HTTPS dashboard URL for remote hosts. The connected agent continues local scheduling during network failure and uploads terminal local run records when connectivity returns. See the [client configuration guide](../docs/client-configuration.md) for packaging, diagnostics, key rotation and restart validation.

```powershell
Get-Service ReliableSchedulerAgent
.\agent\scripts\status.ps1
```

## Run in the foreground (development)

For an environment-only remote development worker, start the [web dashboard](../web/README.md) and create an **Agent execution** API key for your workspace. From the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/launch.ps1
```

Paste the key when prompted. The launcher builds the Rust release and connects to http://localhost:3000. Use `-Url` for a different dashboard URL. This foreground mode handles web claims without a local scheduler journal or persistent result outbox. A file-configured worker or the installed service enables the durable local scheduler and reporting.

The default Windows Rust MSVC toolchain requires Visual Studio C++ Build Tools. The launcher also supports the installed LLVM-MinGW UCRT toolchain with Rust's `stable-x86_64-pc-windows-gnullvm` toolchain.

## Build and run directly

From this directory:

```powershell
cargo build --release --locked
$env:CADENCE_URL = 'http://localhost:3000'
$env:CADENCE_AGENT_KEY = '<agent execution key>'
cargo run --release --locked
```

For the LLVM-MinGW toolchain use `cargo +stable-x86_64-pc-windows-gnullvm build --release --locked`.

For standalone desktop use, launch `agent/Launch.cmd` from the repository root. To run a local worker directly without UI, use `reliable-scheduler-agent.exe --local --state-dir <directory>`. To run with an existing private configuration file, use `reliable-scheduler-agent.exe --config <path>`; its local journal is in the sibling `state` directory.

Keep the key private. Use HTTPS for remote deployments and run the agent on a machine that you trust to execute commands submitted by workspace members. Keep it running to process scheduled jobs.

Create a job with command `echo hello` in the dashboard and click **Run now**. Run history shows the process results. Five-field cron schedules are evaluated in the configured timezone when agents poll. Missed slots follow the job's catch-up policy, failed runs retry according to their settings, and expired claims are recorded as interrupted.

The [web smoke test](../web/README.md) verifies actual command execution and webhook delivery through the agent. Run node scripts/restart-smoke.mjs from agent/ after a release build to verify persistent result recovery across agent restarts.
