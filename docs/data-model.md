# Data model and storage

## Rust local database

The local worker owns `local-scheduler.db` under its private state directory. SQLite uses WAL, synchronous FULL and a 5000 ms busy timeout. The worker holds an exclusive file lock to prevent concurrent scheduler instances for the same journal.

| Table | Purpose |
| --- | --- |
| local_jobs | Definitions and durable next due cursor |
| local_runs | Reserved slots, triggers, current status, retry timestamps and results |
| local_attempts | Per-attempt timestamps, status, exit code and captured output |
| local_events | Ordered failure and interruption notifications |
| local_state | Pause state, worker heartbeat and reporting identity |
| local_reports | Durable result reporting acknowledgement and target |

Scheduled slots have a unique job/slot index and Running work has a unique per-job index. Deleting a definition preserves execution history. Times in the Rust journal are UTC epoch seconds; wire dates are ISO-8601 UTC. See [local.rs](../agent/src/local.rs).

## Legacy C# database

The Windows service owns `%ProgramData%\ReliableScheduler\scheduler.db`. SqliteStore opens it in read/write/create mode with WAL journaling, a 5000 ms busy timeout, shared cache, no connection pooling, and a single in-process lock.

| Table | Primary key | Main fields |
| --- | --- | --- |
| jobs | id (GUID text) | name, enabled, schedule_type/schedule_json, exe_path, arguments, working_dir, timeout_seconds, retry_attempts, retry_delay_seconds, catch_up, interrupted_run, next_run_utc, last_run_utc, last_status, created_utc |
| runs | id (GUID text) | job_id, scheduled_for_utc, started_utc, finished_utc, status, exit_code, attempts, log_file, detail |
| events | id (integer autoincrement) | utc, severity, job_id, message |
| state | key (text) | value; paused is stored as 1 or 0 |

The runs table has an index on job_id and scheduled_for_utc descending. Desktop date/time values are round-trip ISO strings; status and policy names are text. schedule_json contains the polymorphic schedule representation.

Run attempts share a job and scheduled slot, so the slot pair is not a unique database key. The reservation code tests existing non-skipped records and advances the expected schedule cursor atomically. It uses a transaction rather than a unique constraint to coordinate those writes.

Deleting a desktop job removes its definition. The run and event tables have no foreign-key cascade, so historical rows remain. Per-attempt logs are files outside the database.

The service creates missing tables on startup and adds the interrupted_run column if absent. See [SqliteStore.cs](../desktop/src/ReliableScheduler.Service/SqliteStore.cs).

## Web database

![Core web entity relationships](diagrams/web-data-model.svg)

The diagram shows selected fields and principal foreign-key links. The complete source of truth is [schema.prisma](../web/prisma/schema.prisma). Prisma uses SQLite and validates string-valued status, type and role fields in application logic.

| Model | Purpose | Relationships and constraints |
| --- | --- | --- |
| User | Account and profile | Unique email; owns workspaces and creates keys/invitations |
| Session | Session-token hash and expiry | User FK; unique token |
| Workspace | Tenant and plan | Unique slug; owner User FK |
| Membership | Workspace role assignments | User and Workspace FKs; unique userId/workspaceId pair |
| Invitation | Invite email, role, token and expiry | Workspace FK, optional inviter; unique token |
| ApiKey | Key prefix, hash, scopes and revocation | Workspace and creator FKs; unique hashedKey |
| Project | Grouping of jobs | Workspace FK |
| Job | Command, schedule, cursor and execution options | Workspace FK, optional Project FK |
| Run | One run result and execution lease | Job and Workspace FKs; agentKeyId is nullable string, not declared FK |
| AlertRule | Event match, target, threshold and enablement | Workspace FK, optional Job FK |
| WebhookDelivery | Payload, HTTP response code, state and lease | AlertRule FK, optional Run FK; agentKeyId is nullable string |
| Notification | Per-user alert message and read marker | User FK |
| AuditLog | Workspace action, target and metadata | Workspace FK, optional User FK |
| UsageRecord | Monthly run count and compute milliseconds | Unique workspaceId/month pair |
| Subscription | Plan, seat count and billing period | Unique workspaceId (one per workspace) |
| Invoice | Plan, amount, status and timestamps | Workspace FK, unique number |

All web model IDs are cuid strings by default. DateTime fields represent timestamps. Tags are stored as JSON text. Alert payloads and audit metadata are also JSON text.

### Core run fields

| Field | Meaning |
| --- | --- |
| scheduledAt | Due slot or manual trigger time |
| startedAt | Claim time or supplied external start |
| finishedAt | Terminal completion time |
| status | QUEUED, RUNNING, SUCCESS, FAILED, TIMEOUT, SKIPPED or INTERRUPTED |
| trigger | MANUAL, SCHEDULED, CATCH_UP or RETRY |
| attempts | Number of command attempts reported; zero on queuing |
| exitCode, durationMs | Observed process code and elapsed milliseconds |
| stdout, stderr | Retained report output |
| host | Agent host label or external ingest host |
| agentKeyId, leaseUntil | Claim ownership and expiry |

The agent retries within one Run row. The desktop database records separate attempts. There is no unique web constraint on jobId and scheduledAt. The claim transaction uses cursor advancement to avoid repeated schedule materialization.

### Deletion and retention

Workspace deletion cascades many workspace-owned resources. Job deletion cascades runs and sets job references on alert rules to null. Project deletion leaves jobs unassigned. Deleting an alert rule cascades deliveries. Deleting a run sets optional delivery runId references to null.

The schema has no automatic retention-cleanup process. Plan retention days are descriptive limits in the shared configuration. Maintain backups and monitor storage growth.

## Initialization and migration

Web uses `npm run db:push` from web/. The script loads .env if available, defaults DATABASE_URL to file:./dev.db, creates a missing relative database file when needed, and invokes Prisma db push. The application resolves a relative file URL under web/prisma.

This repository currently uses schema push rather than a checked-in Prisma migrations history. Before changing the schema on an existing database, stop writers and back it up. Review Prisma's data-loss prompts. Do not use db:reset for a database containing records you need because it force-resets and seeds.

See [Operations](operations.md) for backup and restore procedures.
