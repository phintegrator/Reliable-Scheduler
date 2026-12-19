# Reliability and security

This document records the implemented mechanisms and the limits relevant to operating both schedulers.

## Execution reliability matrix

| Scenario | Desktop | Web and Rust agent |
| --- | --- | --- |
| Host sleep / scheduler stopped | Startup or next tick applies RunOnce or Skip to stored due slot | Next agent claim evaluates cron cursor, with RUN_ONCE, SKIP or ALWAYS |
| Duplicate scheduled reservation | Unique scheduled-slot index and transaction reserve work while advancing the cursor | Claim transaction creates due rows and advances scheduleCursor together |
| Overlapping run for the same job | Durable active-run checks; automatic due slot is recorded Skipped | Claim excludes job with agent-owned Running row; eligible queued rows wait |
| Nonzero exit / spawn failure | Failure attempt with log and configured retries | Failed status with final output and configured retries |
| Timeout | Attempts process-tree termination, journals Timeout | Windows job-object containment or Unix process-group termination, reports TIMEOUT |
| Process or scheduler crash | Startup marks unfinished runs Interrupted, applies interruption policy | Later claim marks expired lease INTERRUPTED; no automatic reclaim |
| Shutdown during retry wait | Retry state and next eligible attempt time persist; unfinished process attempts are reconciled | Graceful stop attempts an Interrupted report; completed configured-client reports are persisted and replayed after restart |
| Scheduler offline while work queued | Stored next slot and journal survive | Manual queued rows persist; scheduled slots are created when agents poll |
| Result report replay | Desktop internal journal operations are separate | Completion only updates Running rows, so repeated terminal completion avoids duplicate usage |
| Alert delivery uncertainty | Local service events surfaced by tray | HTTP response recorded; expired Sending marked Failed |
| External side effects | Process may have completed before result recorded | Same uncertainty; no exactly-once execution guarantee |

Both schedulers journal available results and attempt to prevent duplicate scheduling. A transaction can reserve a run, but it cannot make an arbitrary external command and its external effects atomic with the database. Jobs that modify external state should use their own idempotency, transaction or reconciliation mechanism.

The Rust local worker restores its persisted pause state during startup. Manual runs and previously queued retries may still execute while schedules are paused.

The web worker's claim lease is fixed and can last much longer than the poll interval. Expiry is checked during later claim requests. It does not prove that the original process stopped. The system does not renew leases, cancel remote jobs, maintain agent heartbeats or recover a completion that was never persisted. Configured agents persist the result before sending and replay it after restart.

## Authentication and trust model

| Boundary | Implemented behavior |
| --- | --- |
| Desktop named pipe | Rust pipe rejects remote connections and grants access to administrators, SYSTEM and the dedicated service SID; standalone mode grants the current pipe owner access |
| Desktop command execution | Installed Rust service runs as LocalService with a dedicated service SID; standalone mode runs as the launching account |
| Cadence account sessions | Passwords are salted and derived with scrypt; random session tokens are stored as SHA-256 hashes with 30-day expiry |
| Cadence cookie | HttpOnly, SameSite=Lax, Secure when request URL is HTTPS, path / |
| Workspace scope | Membership resolved for selected workspace; permissions from shared role map |
| Agent and ingest | x-api-key validated against hashed key, scope and revocation |
| Secret handling | API keys displayed at creation; list omits hashedKey; agent removes execution key from direct job child environment |
| Network alerts | The worker sends payload to configured receiver without the Cadence key |

## Operational security considerations

The desktop pipe permits its authorized callers to submit executable jobs for the worker account. The installed WinForms client requests administrator elevation. Standalone mode uses the current user's authority. Treat all authorized callers as trusted operators of the worker.

Workspace roles that can create or update jobs can configure commands that will execute with the agent account's OS permissions. The worker is not a command sandbox. Use a dedicated execution account with access appropriate to the jobs, and trust workspace users who can configure those jobs. Removing CADENCE_AGENT_KEY from the immediate job environment reduces accidental leakage but is not isolation from same-account processes.

The application currently uses a locally configured SQLite database and has no documented encryption-at-rest requirement. Protect its directory and backups because commands, logs, invitation tokens, targets, user information, and credential hashes may be present. Treat webhook URLs as credentials when the receiver embeds a secret in the URL.

Use HTTPS for remote Cadence traffic. The HTTP receiver configuration is reachable from the agent's own network, and there is no general webhook network allowlist. Keep agent hosts within the intended trust boundary.

## Known boundaries and maintenance

- Desktop has no sleep wake timer, per-job logged-in-user execution, or multi-host control plane integration.
- The web service does not schedule work in the absence of agent polling.
- The Windows agent now has a native service installer and durable pending-result store. Worker affinity, renewable leases, heartbeats and remote cancellation remain unimplemented.
- The web run log retains only the final attempt; temp files may consume disk while commands run.
- Webhook delivery does not implement signing or automatic retransmission of failed sends.
- Email, billing payment processing, scheduled retention cleanup, universal quota enforcement and silent-job/usage-warning alerts are incomplete.
- Health reports API and database availability; it does not establish agent health.
- The profile update endpoint currently returns the full updated user record, and audit/invite read routes apply broad membership access as defined by their handlers. Review response-field exposure and authorization before an untrusted multi-tenant deployment.
- The repository does not include a comprehensive security audit, a distributed execution proof, deployment TLS setup, or real power-loss validation. The included tests cover specific failure cases documented in [Development and testing](development.md).

## Evidence and validation scope

Read the implementation rather than relying on UI labels for behavior. The protocol and persistence code relevant here is located in:

- [Desktop IPC and ACL](../desktop/src/ReliableScheduler.Service/IpcServer.cs)
- [Desktop slot reservation](../desktop/src/ReliableScheduler.Service/SqliteStore.cs)
- [Desktop recovery](../desktop/src/ReliableScheduler.Service/RecoveryService.cs)
- [Web authentication](../web/server/utils/auth.ts)
- [Web agent key authentication](../web/server/utils/agent.ts)
- [Web run claim](../web/server/api/agent/claim.post.ts)
- [Web completion](../web/server/api/agent/complete.post.ts)
- [Rust execution and alert delivery](../agent/src/main.rs)
