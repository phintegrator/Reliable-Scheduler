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

The package contains the Rust agent and a self-contained C# WinForms executable. The client does not need Cargo, the .NET SDK, or project source files. The package contains the installer, status/uninstall scripts, and the agent README. Alternatively pass -BinaryPath pointing to a compiled Windows agent executable.

## 3. Configuration and service behavior

| Setting | Value |
| --- | --- |
| Service name | ReliableSchedulerAgent |
| Display name | Reliable Scheduler Agent |
| Startup | Delayed automatic, before user sign-in |
| Service account | NT AUTHORITY\LocalService, with the service's own SID for its files |
| Recovery | Restart after 10, 30 and 60 seconds; repeat the final recovery action on subsequent failures |
| Failure-action reset | 86400 seconds |
| Service executable | %ProgramData%\ReliableSchedulerAgent\reliable-scheduler-agent.exe |
| Configuration | %ProgramData%\ReliableSchedulerAgent\agent.json |
| Desktop executable | %ProgramData%\ReliableSchedulerAgent\ReliableScheduler.Tray.exe |
| Local job journal | %ProgramData%\ReliableSchedulerAgent\state\local-scheduler.db |
| Pending report | %ProgramData%\ReliableSchedulerAgent\state\pending-run.json |
| Diagnostics | %ProgramData%\ReliableSchedulerAgent\logs\agent.log and one rotated copy |

The installer applies private ACLs for the administrator, SYSTEM and the service SID. The root configuration and executable are read-only to the service identity; its state and logs directories are writable. Credentials are not placed on the service command line. The key is readable by the agent process and by code that runs with the same service token. Do not use untrusted workspace users or commands.

The config file is JSON with url and key fields. The installer manages it. It can also be used by the foreground agent:

```json
{
  "url": "https://your-dashboard.example",
  "key": "cd_live_your_execution_key"
}
```

The example is a placeholder; never include a real key in a committed configuration file.

When configured with a file, the agent persists a completed run report to disk before submitting it. On restart it submits any pending report before claiming new work. An acknowledged report is removed; a report rejected with 404 is preserved as rejected-run-<timestamp>.json for review. Other permanent report errors stop the worker and leave the report for diagnosis.

On a requested stop or shutdown the worker stops claiming, attempts to interrupt the active process tree, and reports an Interrupted outcome. If the control plane is offline, it preserves a completed report for later replay. Windows job objects provide process-tree containment on timeout and process exit. A crash before the result has been persisted can still leave the run's outcome uncertain; the control plane reconciles expired leases.

## 4. Verify the installation

From an administrator terminal:

```powershell
Get-Service ReliableSchedulerAgent
sc.exe qc ReliableSchedulerAgent
sc.exe qfailure ReliableSchedulerAgent
.\agent\scripts\status.ps1
```

Check that the service is Running and Automatic and that failure actions list restart. The installer additionally verifies the delayed-auto registry flag, executable path and service account. In Cadence, the key's Last used timestamp should update when the worker polls. Create a disabled test job with command echo hello, then click Run now and confirm Success plus stdout.

The service running locally does not guarantee that the server is reachable. Inspect the API key's recent activity and service diagnostic log for connection failures or rejected requests. During an outage the agent retries connection attempts.

## 5. Restart and crash validation

Perform the following on a disposable test client with a dedicated workspace key.

| Test | Expected behavior |
| --- | --- |
| Close the installing terminal or sign out | Service remains running and continues polling |
| Restart the client machine | SCM starts the agent automatically after boot. No user logon or password prompt is needed |
| Stop then Start through services.msc or PowerShell | Agent accepts shutdown, stops claiming, and restarts with the same configured key |
| Terminate the agent process unexpectedly | SCM invokes a configured restart action; the new process reconnects |
| Disconnect client from control plane briefly | Polling retries; a completed result stays on disk until the server acknowledges it |
| Restore networking | Pending result is submitted before new work; subsequent claims apply the server's catch-up policy |

Check the Windows service state, process ID, key's Last used timestamp, diagnostics, and job history after each case. Avoid forcing a crash or reboot on machines running important live jobs. The repository includes a process-restart/outbox smoke test, Windows process-tree containment test, and a graceful-stop Rust test, but an actual Windows boot and SCM recovery test must be performed on an installed client.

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

The service lifetime is now independent of an interactive terminal and Windows logon. Cadence still owns the scheduling cursor and queue. The agent must reach Cadence to claim new work, so a running client cannot independently execute web-managed schedules during a control-plane outage. On reconnect, the server applies the configured catch-up policy. Fully offline execution would require a local durable schedule cache and reconciliation protocol.
