# Operations and troubleshooting

## Configuration reference

| Variable or setting | Component | Default / use |
| --- | --- | --- |
| DATABASE_URL | Web schema and development | file:./dev.db, resolved relative to web/prisma |
| NUXT_DATABASE_URL | Web runtime | Runtime override for Prisma data source, use an absolute SQLite file URL for production |
| SESSION_SECRET | Web runtime config | Development placeholder if unset; sessions currently use random server-side stored token hashes |
| HOST / PORT | Built Nitro server | Set to desired bind address/port; launcher development default is 127.0.0.1:3000 |
| CADENCE_URL | Rust agent | Required environment variable; Windows launcher defaults to http://localhost:3000 |
| CADENCE_AGENT_KEY | Rust agent | Required workspace agent:execute credential; launcher prompts if absent |
| ProgramData\ReliableSchedulerAgent | Desktop | Rust journal, logs, private configuration and installed binaries |

Never put credentials in tracked .env.example, documentation or job arguments. For a remote deployment, configure an HTTPS endpoint for Cadence and point the agent at that URL. Use trusted workspace memberships because users permitted to modify jobs can cause execution on the connected host.

## Desktop service operations

In PowerShell, query the installed Windows service:

```powershell
Get-Service ReliableSchedulerAgent
sc.exe qc ReliableSchedulerAgent
sc.exe qfailure ReliableSchedulerAgent
.\desktop\scripts\send-ipc.ps1 -Json '{"id":"ops","command":"ping"}'
```

Use an elevated terminal to start, stop, or restart the service when authorized. Stopping a service can interrupt active jobs. The tray can show status and history, pause/resume automatic ticks, and mute notifications.

The Rust installer registers delayed automatic startup and recovery actions. Uninstall through agent/scripts/uninstall.ps1 from an elevated PowerShell session. This unregisters the service and removes its Start menu shortcut while preserving configuration, journal and logs. The previous C# service has separate legacy maintenance scripts and data.

| Location | Content |
| --- | --- |
| %ProgramData%\ReliableSchedulerAgent | Installed Rust and C# executables and configuration |
| %ProgramData%\ReliableSchedulerAgent\state\local-scheduler.db | Job definitions, runs, attempts, events and reporting state |
| %ProgramData%\ReliableSchedulerAgent\logs\agent.log | Service diagnostics |
| %LOCALAPPDATA%\ReliableSchedulerAgent\local | Standalone journal and logs |
| HKCU\Software\ReliableScheduler | Tray preferences |
| HKCU\Software\Microsoft\Windows\CurrentVersion\Run | Tray startup setting |

Inspect the most recent service messages:

```powershell
Get-Content "$env:ProgramData\ReliableSchedulerAgent\logs\agent.log" -Tail 50
```

## Web deployment

From web/:

```powershell
npm ci
npm run db:push
npm run build
$env:HOST = '127.0.0.1'
$env:PORT = '3000'
node .output/server/index.mjs
```

For a deployment using a separate SQLite database, set DATABASE_URL for initialization and NUXT_DATABASE_URL to an equivalent absolute file URL for the running build. Confirm the data location before starting agents. Ensure the runtime account has write access to the chosen database directory.

Use a suitable service manager or supervisor to keep the built web process running in a deployment. The repository contains no preconfigured web service registration or reverse proxy configuration. The web PowerShell launcher starts a development server.

## Agent operations

The recommended Windows execution path is the [agent service installer](client-configuration.md). It configures the API URL, execution key, LocalService account, delayed automatic startup and SCM restart actions. The foreground launcher remains available for development.

```powershell
Get-Service ReliableSchedulerAgent
sc.exe qfailure ReliableSchedulerAgent
.\agent\scripts\status.ps1
```

Configuration, pending results and diagnostics are stored in %ProgramData%\ReliableSchedulerAgent. A configured worker replays its pending run report before claiming new work. The Windows installer protects its files with administrator, SYSTEM and service SID ACLs.

Use one key per execution installation. Revoke the key if decommissioning a host. Revocation rejects subsequent claims; a command that has already been launched is not cancelled by key revocation.


## Backup and restore

Take backups when the relevant processes are stopped or use a SQLite-consistent backup method. The desktop uses WAL mode, so copying only the main database file while the service is writing can omit uncheckpointed transactions.

For an offline copy:

1. Drain or review active jobs.
2. Stop the desktop service or web server as appropriate. Stop the agents that might be submitting results.
3. Copy the desktop data directory (journal, any WAL/SHM files, and logs), the web database and its sidecar files, or the agent configuration and state directory as appropriate to a dated, access-controlled backup location.
4. Verify that the backup opens on a separate test instance before relying on it.
5. Restart the original processes.

To restore, stop writers, back up the current state separately, copy the chosen database (and matching sidecar files if present) into the configured location, then start the components and inspect queued/interrupted runs. A restored database can contain older cursors and job configurations. Review those before enabling unattended execution.

## Troubleshooting

| Symptom | Inspect | Resolution |
| --- | --- | --- |
| Tray cannot connect | Get-Service, ping and service logs | Start or repair the service; check pipe permission and duplicate local instances |
| Desktop commands fail with path error | Program and working directory | Use an absolute executable path and existing directory accessible to the service account |
| Desktop scheduled job not firing | Enabled, pause state, next run, tick and history | Verify the stored schedule, resume as appropriate and inspect skipped/interrupted rows |
| Web cannot open database | DATABASE_URL, NUXT_DATABASE_URL and directory rights | Stop existing web writers, apply db:push against the intended file and restart |
| Prisma generation reports EPERM on Windows | Running Node server holding the Prisma engine DLL | Stop the server before regenerating the Prisma client |
| Agent exits with missing environment variable | CADENCE_URL and CADENCE_AGENT_KEY | Set both or use the Windows launcher prompt |
| Claim rejected 403 | Workspace execution key scope and revokedAt | Generate a valid agent:execute key for the intended workspace |
| Queued run stays queued | Whether an agent is polling, job enabled state, existing Running row | Start a connected agent, review disabled scheduled jobs and inspect current run lease |
| Long Running run | Agent console, job timeout, retry delay, lease expiry | Check whether a command remains active; interrupted status is reconciled on a later claim |
| Agent cannot compile on Windows | Rust toolchain and linker | Use MSVC Build Tools or LLVM-MinGW UCRT with stable-x86_64-pc-windows-gnullvm |
| Webhook PENDING | Agent connected, rule enabled and supported channel | Start execution agent and verify the configured target is reachable from the agent |
| Webhook FAILED | HTTP response code or missing code | Inspect receiver logs and network; the current worker does not automatically resend failed deliveries |
| Health operational but no jobs run | Agent process and queue | The health endpoint checks API/database availability only |
| Checkout unavailable | Billing provider integration | Payment-provider plan changes are unimplemented |

For failure handling and known boundaries, see [Reliability and security](reliability-security.md).
