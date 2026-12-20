# Install and configure a Windows execution client

Install the Rust execution service and native C# WinForms client on each Windows execution host. Local-only operation requires no Cadence workspace or key. Connected operation authenticates to a single workspace. Windows Service Control Manager manages the worker lifetime.

![Windows execution client lifecycle](diagrams/agent-service.svg)

## Local-only installation

Open administrator PowerShell and run:

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -LocalOnly
```

Open Reliable Scheduler Client from the Start menu, or run the packaged ReliableScheduler.Tray.exe. For a standalone trial without service installation, double-click the packaged desktop executable beside the Rust worker.

## 1. Prepare the optional control plane and key

1. Start or deploy the Cadence web application.
2. Open the intended workspace, go to API keys, and create a key with the **Agent execution** scope. Name it after the host so its last-used time is useful.
3. Copy the one-time secret. The service installer prompts for the key without displaying it.

For an already installed local-only service, open the native client and select **Cadence setup**. Enter the dashboard URL and paste the execution key. The dialog displays credential verification, workspace approval, service restart and reporting confirmation. A success or pending message follows the restart. The local database is retained; current job inventory and previously unbound completed runs are uploaded to the selected workspace. Cadence confirms inventory only after the server commits the upload and displays the host, count and last confirmed time on the API keys page.

For a different machine, use a dashboard URL that is reachable from that machine. localhost refers to the client itself. Deploy remote connections over HTTPS.

The authenticated GET /api/agent/status endpoint verifies the workspace and execution scope without claiming a job.

## 2. Install the Windows service

On the execution host, open PowerShell as administrator. From the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -Url 'http://localhost:3000'
```

Replace the URL with the deployed dashboard address when installing on a remote host. Paste the agent key when prompted. The installer validates the configuration, attempts to verify the key online, builds or copies the executable, creates the service configuration and starts it. A temporary network outage does not prevent installation.

### Distribute to a machine without Rust

On a Windows build machine with the required Rust toolchain and .NET 10 SDK:

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/package.ps1
```

Copy the generated agent/dist/ReliableSchedulerClient directory to the client host. In an administrator terminal from that package directory:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/install.ps1 -Url 'https://your-dashboard.example'
```

The package contains the Rust agent and a self-contained C# WinForms executable. The client does not need Cargo, the .NET SDK, or project source files. The package contains installer, launcher, status/uninstall scripts, an installation guide, component READMEs and the complete documentation with D2 diagrams and animated SVGs. Alternatively pass `-BinaryPath` pointing to a compiled Windows agent executable with the WinForms executable beside it, or specify `-ServiceOnly` for a headless installation.

## 3. Configuration and service behavior

| Setting | Value |
| --- | --- |
| Service name | ReliableSchedulerAgent |
| Display name | Reliable Scheduler Agent |
| Startup | Delayed automatic, independent of user sign-in |
| Service account | NT AUTHORITY\LocalService, with the service's own SID for its files |
| Recovery | Restart after 10, 30 and 60 seconds; repeat the final recovery action on subsequent failures |
| Failure-action reset | 86400 seconds |
| Service executable | %ProgramData%\ReliableSchedulerAgent\reliable-scheduler-agent.exe |
| Configuration | %ProgramData%\ReliableSchedulerAgent\agent.json |
| Desktop executable | %ProgramData%\ReliableSchedulerAgent\ReliableScheduler.Tray.exe |
| Local job journal | %ProgramData%\ReliableSchedulerAgent\state\local-scheduler.db |
| Pending web-claimed result | %ProgramData%\ReliableSchedulerAgent\state\pending-run.json |
| Local reporting queue | local_reports table in local-scheduler.db |
| Diagnostics | %ProgramData%\ReliableSchedulerAgent\logs\agent.log and one rotated copy |

The installer applies private ACLs for the administrator, SYSTEM and the service SID. The root configuration and executable are read-only to the service identity; its state and logs directories are writable. Credentials are not placed on the service command line. The key is readable by the agent process and by code that runs with the same service token. Do not use untrusted workspace users or commands.

The installer manages the configuration file. Local-only settings contain `{"localOnly":true}`. Connected settings contain url, key and `localOnly: false`. A file-configured foreground worker may also use these settings:

```json
{
  "url": "https://your-dashboard.example",
  "key": "cd_live_your_execution_key",
  "localOnly": false
}
```

The example is a placeholder; never include a real key in a committed configuration file.

The connected worker persists a completed web-claimed run report to disk before submitting it. On restart it submits any pending report before claiming new web work. An acknowledged report is removed; a report rejected with 404 is preserved as `rejected-run-<timestamp>.json` for review. Other permanent report errors pause the remote claim loop and leave the report for diagnosis. The configured service retries the remote loop after 15 seconds while local scheduling remains available.

On a requested stop or shutdown the worker stops claiming, attempts to interrupt active process trees, and records Interrupted outcomes. Local queued work and retry timestamps remain durable in SQLite. A configured remote completion is preserved for later replay if the control plane is offline. Windows job objects provide process-tree containment on timeout and process exit. A crash before a remote result has been persisted can leave its outcome uncertain; later claims reconcile expired leases.

## 4. Verify the installation

From an administrator terminal:

```powershell
Get-Service ReliableSchedulerAgent
sc.exe qc ReliableSchedulerAgent
sc.exe qfailure ReliableSchedulerAgent
.\agent\scripts\status.ps1
```

Check that the service is Running and Automatic and that failure actions list restart. The installer additionally verifies the delayed-auto registry flag, executable path and service account. Open the native WinForms client and confirm the worker heartbeat. Create a disabled local test job using an absolute path to `cmd.exe` and arguments `/D /C echo hello`, then click Run now and confirm Success plus the captured stdout in History. In connected mode also confirm the key's Last used timestamp updates and the mirrored local result appears in Cadence. Test a separate disabled web-managed job with `echo hello` to verify the remote claim path.

The service running locally does not guarantee that the server is reachable. Inspect the API key's recent activity and service diagnostic log for connection failures or rejected requests. During an outage the agent retries connection attempts.

## 5. Restart and crash validation

Perform the following on a disposable test client with a dedicated workspace key.

| Test | Expected behavior |
| --- | --- |
| Close the desktop UI, close the installing terminal or sign out | Installed service remains running and continues local execution and configured polling |
| Restart the client machine | SCM starts the agent automatically after boot. No user logon or password prompt is needed |
| Stop then Start through services.msc or PowerShell | Agent accepts shutdown, stops claiming, and restarts with the same configured key |
| Terminate the agent process unexpectedly | SCM invokes a configured restart action; the new process reconnects |
| Disconnect client from control plane briefly | Local schedules continue and terminal local results remain in SQLite. Remote claims retry. A completed web-claimed result stays on disk until acknowledgment |
| Restore networking | Pending web completion is submitted before further web claims; the local reporting loop uploads pending local results independently |

Check the Windows service state, process ID, local heartbeat, diagnostics and job history after each case. In connected mode inspect the reporting counter and key's Last used timestamp. The repository includes a process-restart/outbox smoke test, Windows process-tree containment test, Rust local restart tests, a C#–Rust client smoke test, an outage/replay reporting test, and an elevated installation smoke test. Real SCM installation, graceful restart and forced worker crash recovery have been exercised on a Windows test host. An actual Windows boot and power-loss check remain operator validation steps. See [development and testing](development.md) for commands and safe test-host requirements.

## 6. Change settings, maintain or uninstall

To change the dashboard URL, rerun install.ps1 with -Url. To rotate the key, create a new execution key, rerun with -ReplaceKey, and paste the new key. The installer retains the existing URL and key on an upgrade when no replacement is supplied. It stops an existing registered agent before replacing the executable/configuration and starts it again. Avoid rotating a key while its run result is pending because completion requires the original claiming key.

```powershell
Restart-Service ReliableSchedulerAgent
Stop-Service ReliableSchedulerAgent
Start-Service ReliableSchedulerAgent
```

Use the uninstaller to unregister the service:

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/uninstall.ps1
```

The uninstaller leaves configuration, executable, result state and logs in ProgramData. Revoke the key from the dashboard when retiring the host, and remove retained files when no longer needed.

## Scheduling during outages

Local jobs are fully defined and scheduled in the Rust journal, so they execute without a Cadence connection. Connected installations upload terminal local results when the reporting endpoint becomes reachable. When the configured URL or workspace changes, unacknowledged outbox results are rebound automatically to the new target; acknowledged results are not re-sent. Web-managed jobs use Cadence's schedule cursor and claim queue, and require a connected worker for new claims. On reconnect, the server applies the web job's catch-up policy. See [local reporting](web-agent.md#local-job-monitoring-in-cadence) for acknowledgement behavior.
