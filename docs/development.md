# Development and testing

## Build independently

Run commands from the indicated component directory. Do not run the desktop service console alongside an installed service using the same journal and pipe.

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

For development, use npm run dev. For a built server, use node .output/server/index.mjs. npm run db:seed inserts sample fixture data into the configured database. Use a development database. npm run db:reset force-resets the configured database and seeds it.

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
```

The executable is in agent/target/release. Cargo.lock pins dependencies. The worker uses reqwest with native TLS, Tokio, serde and tempfile, plus native Windows service and job-object APIs. Run cargo test --locked for the graceful-stop test. From agent/, run node scripts/restart-smoke.mjs after building the release to verify persistence and replay of a completed report across an abrupt agent restart, plus termination of an active Windows child process tree. See [Client configuration](client-configuration.md) for the elevated SCM installation and reboot verification procedure.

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

A separate live smoke script requires a reachable desktop service. It creates temporary jobs, verifies real successful, failed/retried, timed-out and scheduled runs, and removes those job definitions.

```powershell
.\desktop\scripts\reliability-smoke.ps1
```

The service runs jobs under its account and the smoke script writes real journal/log records. Run it on a test service. Unit and live tests do not reproduce every Windows power-loss, reboot, daylight-saving, or process-tree edge case.

## Web plus agent smoke test

Start with an isolated database. First build the Rust release as above. In one terminal, from web/:

```powershell
$env:DATABASE_URL = 'file:./agent-smoke.db'
npm run db:push
npm run dev -- --host 127.0.0.1 --port 3189
```

In another terminal, from web/:

```powershell
node scripts/agent-smoke.mjs ../agent/target/release/reliable-scheduler-agent.exe
```

The smoke test registers a workspace on the selected server, creates a key, creates manual test jobs and one cron job, and starts the actual agent executable. It also starts a local HTTP receiver for a failure alert. It waits for the queued runs to finish and verifies success output, failure exit code 7, two attempts for the retry case, timeout, a 204 webhook response with the correct run ID and no leaked agent header, and a scheduled execution containing the expected output. The script terminates the worker and closes the receiver when finished. Test workspace records remain in the isolated database.

The default URI is http://127.0.0.1:3189; set CADENCE_URL to select another test server. The executable path is optional and defaults to the Windows debug artifact. Run the smoke only on an isolated development server because it creates real records and invokes commands.

## Diagram maintenance

[D2 sources](diagrams/) are the editable documentation diagrams. They use a shared [palette](diagrams/palette.d2), accessible title/description metadata, ELK orthogonal routing, consistent status colors and SVG outputs. The ERD uses selected SQL-table fields with high-contrast headers.

Install D2 using your platform's package manager. On Windows the package can be installed with `winget install --id Terrastruct.D2 --exact`. See the [D2 import documentation](https://d2lang.com/tour/imports/) for the shared palette syntax.

From the repository root, regenerate all SVGs:

```powershell
.\docs\render-diagrams.ps1
```

The script requires D2 on PATH. It validates and renders each diagram, excluding the shared palette. Edit the D2 source and regenerate its SVG together, so documentation stays readable without a local renderer.

## Changes by component

- Change the desktop job model and IPC representation together in Core. Keep existing journal records readable when extending SqliteStore.
- Keep desktop reserve-and-advance and interruption behavior covered by the reliability checks.
- For web schema changes, update schema.prisma, regenerate Prisma Client, and test with a separate database before applying to real data.
- Keep runtime job fields, permission checks and configuration validation synchronized with UI form inputs.
- When changing the agent protocol, update both server endpoint validation and Rust serde structs. Test with a live worker and the smoke script.
- Keep component READMEs and the documentation index current when changing launch paths or capabilities.
