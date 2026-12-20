# Cadence web dashboard

See the [web and agent guide](../docs/web-agent.md), [HTTP API reference](../docs/http-api.md), [data model](../docs/data-model.md), and [operations guide](../docs/operations.md).

Nuxt dashboard, authenticated HTTP API, Prisma schema and SQLite database for web-managed schedules, external ingest and monitoring of connected Rust local run results.

## Run locally

Use the Node version range declared in `package.json` (`^22.22.3 || ^24.15.0 || >=26.0.0`). From this directory:

```powershell
npm ci
npm run db:push
npm run dev
```

Or from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File web/scripts/launch.ps1
```

Open http://localhost:3000. Register or sign in, then create an **Agent execution** key under API keys. Follow the [agent setup](../agent/README.md) to execute queued and scheduled jobs. New registrations receive a verification email; with no `SMTP_URL` configured, the verification/reset/invite link is written to the server console (`[cadence mail:outbox]`). Verification is required before accepting workspace invitations. New workspaces can also be verified by setting `SMTP_URL`, `MAIL_FROM`, and `NUXT_PUBLIC_APP_URL` (see `.env.example`).

The connected Windows service also reports terminal results from its local scheduler. Those local schedules are configured in the native WinForms client, execute during web outages, and appear as disabled monitoring jobs in Cadence when reported. See [local job monitoring](../docs/web-agent.md#local-job-monitoring-in-cadence) and [API protocol](../docs/http-api.md#local-run-report).

The default database is `prisma/cadence.db`. Settings can be supplied through `.env` (see `.env.example`) or environment variables. `npm run db:push` initializes or updates a development file and preserves existing rows where possible; `npm run db:migrate` applies the checked-in Prisma baseline migration to a fresh or production database. Register your own account to create an empty workspace, then connect the installed Windows client. `npm run db:seed` and `npm run db:reset` operate exclusively on `prisma/demo.db`. Use a separate database URL for smoke tests. All OAuth/password/verify/invite flows and private webhook testing are controlled by the env values in `.env.example`; keep `ALLOW_PRIVATE_WEBHOOKS=0` outside local tests.

## Build and verify

From this directory:

```powershell
npm run typecheck
npm run build
```

The end-to-end smoke test uses a running test server on port 3189 and a compiled Rust agent. Initialize a separate test database and start the server in one terminal:

```powershell
$env:DATABASE_URL = 'file:./agent-smoke.db'
$env:ALLOW_PRIVATE_WEBHOOKS = '1'
npm run db:push
npm run dev -- --host 127.0.0.1 --port 3189
```

In another terminal, from this directory:

```powershell
node scripts/agent-smoke.mjs ../agent/target/release/reliable-scheduler-agent.exe
```

The smoke test registers a test workspace and exercises real success, failure, retries, timeout, webhook delivery, and cron execution. See the [agent README](../agent/README.md) to build the executable first.

To exercise the connected local scheduler's offline operation and acknowledgement replay against the same isolated server on Windows, use Node 22.5 or newer:

```powershell
node scripts/local-report-smoke.mjs ../agent/target/release/reliable-scheduler-agent.exe
```

The test deliberately loses a successful local-report response, restarts the worker, and verifies that replay creates only one run and no duplicate usage. See [development and testing](../docs/development.md) for test details.

Transactional mail (verification, password reset, invitations) uses `SMTP_URL` when configured and otherwise logs to the server outbox. Alert email delivery and payment checkout still require provider integration.
