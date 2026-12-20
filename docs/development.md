# Development and testing

## Build independently

Run commands from the repository root unless a different component directory is shown. Each Rust scheduler instance requires its own journal and pipe; the worker rejects a concurrent scheduler using the same journal lock.

### Desktop

```powershell
dotnet build desktop/src/ReliableScheduler.Tray/ReliableScheduler.Tray.csproj -c Release
powershell -ExecutionPolicy Bypass -File agent/scripts/package.ps1
```

Launch the supported WinForms client and Rust worker together from the repository root:

```powershell
.\agent\Launch.cmd
```

Standalone mode uses a separate current-user journal. The cross-language smoke test constructs isolated data stores and exercises the actual C# client and Rust worker:

```powershell
dotnet run --project desktop/tests/ReliableScheduler.ClientSmoke -c Release -- agent/target/release/reliable-scheduler-agent.exe
```

### Web

```powershell
cd web
npm ci
npm run db:push
npm run typecheck
npm run build
```

Use the Node version required by `web/package.json` (`^22.22.3 || ^24.15.0 || >=26.0.0`). `npm run db:migrate` applies the checked-in Prisma migration for a fresh or production database; `db:push` remains convenient for existing development files.

Run `node --import tsx scripts/schedule-builder-smoke.mjs` from `web/` to check five-field builder conversion, calendar modifiers, day-field logic, timezones and invalid input. With an isolated web server running on port 3189, run `node scripts/schedule-validation-smoke.mjs` to check that invalid create and update requests are rejected and the persisted schedule stays intact.

For development, use npm run dev. For a built server, use node .output/server/index.mjs. The ordinary database is initialized without sample data. npm run db:seed replaces the fixtures in prisma/demo.db, and npm run db:reset recreates that demo database. To view those fixtures, explicitly launch the web server with DATABASE_URL=file:./demo.db. The configured operational database is not used by either demo command.

Nuxt file-based routing maps `server/api/jobs/index.post.ts` to POST /api/jobs and `server/api/jobs/[id].get.ts` to GET /api/jobs/:id. UI calls use app/composables/useApi.ts and workspace context. Server data operations use the shared Prisma client in server/utils/db.ts.

### Rust agent

```powershell
cd agent
cargo fmt --check
cargo check --locked
cargo build --release --locked
```

On a Windows machine using LLVM-MinGW UCRT instead of the default MSVC toolchain, select the installed toolchain explicitly:

```powershell
cargo +stable-x86_64-pc-windows-gnullvm build --release --locked
cargo +stable-x86_64-pc-windows-gnullvm test --locked
```

The executable is in agent/target/release. Cargo.lock pins dependencies. The worker uses reqwest with native TLS, Tokio, serde, rusqlite, fs2 and tempfile, plus native Windows service and job-object APIs. Run `cargo test --locked` for local scheduling, retry persistence, interruption recovery, graceful stop and real offline worker restart tests. From agent/, run `node scripts/restart-smoke.mjs` after building the release to verify persistence and replay of a completed remote report across an abrupt agent restart, plus termination of an active Windows child process tree. See [Client configuration](client-configuration.md) for the elevated SCM installation and reboot verification procedure.

## Legacy C# service reliability tests

The [test program](../desktop/tests/ReliableScheduler.ReliabilityTests/Program.cs) reports seven checks.

| Check | Scope |
| --- | --- |
| Atomic reservation | A schedule reservation and next-cursor write succeed together and duplicate reservation is rejected |
| Scheduled tick | A due job runs through the normal scheduler path |
| Require review recovery | Unfinished run becomes Interrupted and is left for inspection |
| Retry after restart | First interruption for a slot can trigger a new attempt |
| Skip interrupted recovery | Interrupted record is preserved according to Skip policy |
| Repeated interruption guard | A second interruption for a slot requires review |
| Multiple missed intervals | The stored missed slot is handled and the cursor advances beyond the backlog |

A separate legacy live smoke script requires the old C# service and its original pipe. It creates temporary jobs, verifies real successful, failed/retried, timed-out and scheduled runs, and removes those job definitions. For the current Rust worker, use the cross-language smoke test above.

```powershell
.\desktop\scripts\reliability-smoke.ps1
```

The service runs jobs under its account and the smoke script writes real journal/log records. Run it on a test service. Unit and live tests do not reproduce every Windows power-loss, reboot, daylight-saving, or process-tree edge case.

## Web plus agent smoke test

Start with an isolated database. First build the Rust release as above. In one terminal, from web/:

```powershell
$env:DATABASE_URL = 'file:./agent-smoke.db'
$env:ALLOW_PRIVATE_WEBHOOKS = '1'
npm run db:push
npm run dev -- --host 127.0.0.1 --port 3189
```

In another terminal, from web/:

```powershell
node scripts/agent-smoke.mjs ../agent/target/release/reliable-scheduler-agent.exe
```

The smoke test registers a workspace on the selected server, creates a key, creates manual test jobs and one cron job, and starts the actual agent executable. It also starts a local HTTP receiver for a failure alert. It waits for the queued runs to finish and verifies success output, failure exit code 7, two attempts for the retry case, timeout, a 204 webhook response with the correct run ID and no leaked agent header, and a scheduled execution containing the expected output. The script terminates the worker and closes the receiver when finished. Test workspace records remain in the isolated database.

The default URI is http://127.0.0.1:3189; set CADENCE_URL to select another test server. The executable path is optional and defaults to the Windows debug artifact. Run the smoke only on an isolated development server because it creates real records and invokes commands. The local HTTP alert receiver requires `ALLOW_PRIVATE_WEBHOOKS=1` on the server and the agent; the agent smoke script sets it for the spawned agent, and the server terminal above sets it for Cadence. Never enable that flag on an untrusted deployment.

### Local reporting outage and acknowledgement replay

Using the same isolated server and a Windows build of the Rust agent, run from `web/` with Node 22.5 or newer (Node 24 recommended because the smoke uses the built-in SQLite API):

```powershell
node scripts/local-report-smoke.mjs ../agent/target/release/reliable-scheduler-agent.exe
```

The smoke creates a temporary local journal, saves a real one-time job through standalone IPC, switches to a configured connected worker and simulates an unavailable control plane through an HTTP proxy. It checks that local execution succeeds before networking is restored. The proxy then drops the first acknowledgement after the real Cadence server commits. The worker is restarted and must replay the same result, mark the journal acknowledgement, preserve one mirrored run and avoid duplicate usage. The test also verifies that mirrored jobs cannot be edited or triggered from the web API. It revokes its test key and removes its temporary journal on completion.

### Real Windows service installation and crash recovery

This smoke requires a fresh disposable Windows execution host without an existing ReliableSchedulerAgent service or its ProgramData installation directory. It installs the actual service and leaves it running with a disabled test job and its history available for inspection. Run only in administrator PowerShell after building the package, from the repository root:

```powershell
.\agent\scripts\service-smoke.ps1 -Package (Resolve-Path agent/dist/ReliableSchedulerClient).Path -Log (Join-Path (Get-Location) 'agent/target/service-smoke.log')
```

The script checks service startup and administrator IPC, executes a harmless command as LocalService, inspects the captured attempt output, verifies graceful restart and durable history, then terminates the verified service process while no jobs are active. SCM must restart the worker with a new process ID. The test checks delayed automatic startup configuration and opens the native client. It does not restart Windows. Verify real boot startup separately when the host can be rebooted.

## Diagram maintenance

[D2 sources](diagrams/) are the editable documentation diagrams. They use a shared [palette](diagrams/palette.d2), accessible title/description metadata, ELK orthogonal routing, consistent status colors and SVG outputs. The ERD uses selected SQL-table fields with high-contrast headers.

Install D2 v0.11.0 or later using your platform's package manager. On Windows the package can be installed with `winget install --id Terrastruct.D2 --exact`. See the [D2 import documentation](https://d2lang.com/tour/imports/) for the shared palette syntax and [D2 animation documentation](https://d2lang.com/tour/animation/) for step playback.

From the repository root, regenerate all SVGs:

```powershell
.\docs\render-diagrams.ps1
```

The script requires D2 on PATH. It validates, motion-lints and renders each diagram, excluding the shared palette. The shared `flow` edge class uses D2's animated stroke to show the direction of the main execution and data paths. Apply this class selectively to meaningful connections; alternate outcomes and data-model relationships use static edges. D2 suppresses animated connection motion when the browser requests reduced motion. Sources ending in `-animation.d2` use four-second board intervals and short transitions. D2's storyboard command can preview keyframes before publication. Edit the D2 source and regenerate its SVG together.

## Changes by component

- Change the C# desktop models and Rust IPC mapping together. Keep existing Rust journal records readable when extending `agent/src/local.rs`.
- Keep desktop reserve-and-advance and interruption behavior covered by the reliability checks.
- For web schema changes, update schema.prisma, regenerate Prisma Client, and test with a separate database before applying to real data.
- Keep runtime job fields, permission checks and configuration validation synchronized with UI form inputs.
- When changing the agent protocol, update both server endpoint validation and Rust serde structs. Test with a live worker and the smoke script.
- Keep component READMEs and the documentation index current when changing launch paths or capabilities.
