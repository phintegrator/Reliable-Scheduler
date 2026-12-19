# Cadence web dashboard

See the [web and agent guide](../docs/web-agent.md), [HTTP API reference](../docs/http-api.md), [data model](../docs/data-model.md), and [operations guide](../docs/operations.md).

Nuxt dashboard, authenticated HTTP API, Prisma schema and SQLite database for web-managed schedules and run history.

## Run locally

From this directory:

```powershell
npm ci
npm run db:push
npm run dev
```

Or from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File web/scripts/launch.ps1
```

Open http://localhost:3000. Register or sign in, then create an **Agent execution** key under API keys. Follow the [agent setup](../agent/README.md) to execute queued and scheduled jobs.

The default database is `prisma/dev.db`. Settings can be supplied through `.env` (see `.env.example`) or environment variables. Database initialization preserves existing data.

## Build and verify

From this directory:

```powershell
npm run typecheck
npm run build
```

The end-to-end smoke test uses a running test server on port 3189 and a compiled Rust agent. Initialize a separate test database and start the server in one terminal:

```powershell
$env:DATABASE_URL = 'file:./agent-smoke.db'
npm run db:push
npm run dev -- --host 127.0.0.1 --port 3189
```

In another terminal, from this directory:

```powershell
node scripts/agent-smoke.mjs ../agent/target/release/reliable-scheduler-agent.exe
```

The smoke test registers a test workspace and exercises real success, failure, retries, timeout, webhook delivery, and cron execution. See the [agent README](../agent/README.md) to build the executable first.

Email and payment checkout require provider integration.
