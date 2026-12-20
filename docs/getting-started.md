# Getting started

## Choose a scheduling path

| Need | Component |
| --- | --- |
| Schedule a script on one Windows machine, including after sign-out or reboot | Rust service and C# WinForms client |
| Manage jobs from a browser and execute them on a connected machine | Cadence web dashboard and Rust agent |
| Run local jobs offline and monitor completed results from a browser | Connected Rust service and WinForms client |
| Send outcomes from an existing external scheduler | Cadence ingest API |

The Rust worker stores local jobs in its SQLite journal. The web dashboard stores workspace jobs in a separate database. The connected service reports local terminal results without transferring schedule ownership. Local-only installation requires no workspace key.

## Prerequisites

| Component | Build and runtime |
| --- | --- |
| Desktop | Windows, Rust and .NET 10 SDK to build from source; administrative privileges to install the service |
| Web | Node.js and npm compatible with the locked Nuxt dependencies; SQLite via Prisma |
| Agent | Rust with Cargo; on Windows, MSVC C++ Build Tools or the LLVM-MinGW UCRT toolchain and matching Rust target |

A published self-contained desktop package includes the .NET runtime. Python and PowerShell samples require their respective interpreter on the scheduling host.

## Path A — Windows desktop

From the repository root:

```powershell
.\desktop\Install.cmd
.\desktop\Launch.cmd
```

For a trial without registering a Windows service, run only `.\agent\Launch.cmd`. The client starts a standalone worker under the current user and keeps its journal separately from the installed service. Use the installed service for automatic reboot startup and unattended execution.

The installer requests elevation, publishes or copies the service and tray binaries, registers the service with delayed automatic start, configures recovery, and starts it. The WinForms client is installed on desktop-capable Windows systems.

1. Open the dashboard from the tray menu.
2. Choose Add job.
3. Give it a name, use the full path to a trusted executable, and specify arguments and a working directory.
4. Choose a schedule, timeout, retry count and catch-up policy.
5. Select Save and test with Run now.
6. Run now opens History. Double-click a run to check actual attempt output, timestamps and exit codes.

For a harmless Windows test, use the executable `C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe` (adjust for your Windows installation), arguments `-NoProfile -Command "Write-Output 'scheduler smoke'"`, and an existing working directory.

See [Desktop scheduler](desktop.md) for schedule details, packaging and recovery.

## Path B — Cadence and Rust agent

From the repository root, open the first terminal:

```powershell
powershell -ExecutionPolicy Bypass -File web/scripts/launch.ps1
```

The script installs dependencies if absent, applies the Prisma schema and starts the web server on localhost port 3000. Open http://localhost:3000, register or sign in, and create an API key with the Agent execution scope. Registration requires email verification before accepting invitations; until `SMTP_URL` is configured, the verification, password-reset and invite links are printed to the server console as `[cadence mail:outbox]`. Use the Account/Profile settings to manage the four notification preferences.

On the client machine, open a second terminal as administrator from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -Url 'http://localhost:3000'
```

Paste the key at the secure prompt. The installer builds the locked Rust release, registers the native Windows service with automatic startup and restart actions, and starts polling. Use `-Url` with the reachable dashboard URL. See [Client configuration](client-configuration.md) for packaging and reboot verification.

In the dashboard:

1. Create a job called `hello-world`.
2. Set the command to `echo hello`, schedule to `* * * * *` and timezone to `UTC`.
3. Set retries to zero and timeout to 10 seconds for a quick test.
4. Click Run now, then open the run history.
5. Confirm that the run changes from Queued to Running to Success and that stdout contains `hello`.
6. Leave the agent running across a minute boundary to observe a scheduled execution. Disable or delete this test job afterwards.

The agent executes the command as its own operating-system account. On Windows it uses cmd.exe; on Unix-like systems it uses sh. Keep the test key private and revoke it when it is no longer needed.

To check local reporting, open the installed WinForms client on the same host, create and run a disabled local test job as described in Path A, then inspect the reporting status and the corresponding mirrored job history in Cadence. The local schedule remains editable only in the native client.

## Path C — Ingest an external run

Create an API key with the Runs write scope. Supply the key through an environment variable and send an actual result from your external scheduler.

```powershell
$headers = @{ 'x-api-key' = $env:CADENCE_INGEST_KEY }
$body = @{ jobName = 'external-backup'; status = 'SUCCESS'; exitCode = 0; durationMs = 820 } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri 'http://localhost:3000/api/ingest' -Headers $headers -ContentType 'application/json' -Body $body
```

The API returns accepted and rejected entries. An unknown job name creates a disabled ingest-managed job. Ingest records the supplied outcome and does not execute a command. See [HTTP API](http-api.md).

## Next steps

- [Architecture](architecture.md) explains how components communicate.
- [Operations](operations.md) covers deployment, configuration and troubleshooting.
- [Development and testing](development.md) explains builds and smoke tests.
