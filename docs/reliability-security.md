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
| Result report replay | Connected clients persist local report target and acknowledgement; web ingestion deduplicates workspace/client/run identity | Completion only updates Running rows; configured remote completion is persisted before sending |
| Control-plane outage | Local schedules and retries continue, local results accumulate in SQLite | New web claims wait for connectivity; saved remote completion is replayed before further claims |
| Alert delivery uncertainty | Local service events surfaced by tray | HTTP response recorded; expired Sending marked Failed |
| External side effects | Process may have completed before result recorded | Same uncertainty; no exactly-once execution guarantee |

Both scheduling paths journal available results and attempt to prevent duplicate scheduling. A committed reservation tracks the run, while external process effects remain outside the database transaction. Jobs that modify external state should use their own idempotency, transaction or reconciliation mechanism.

The Rust local worker restores its persisted pause state during startup. Manual runs and previously queued retries may still execute while schedules are paused.

The local worker records a heartbeat approximately once per second; `ping` rejects a stale heartbeat of six seconds or more. Connected workers additionally record local reporting status. The web worker's claim lease is fixed and expiry is checked during later claim requests. Lease expiry records a run as Interrupted with at least one attempt, notifies members and evaluates alerts without establishing that its original process stopped. Web leases are unrenewed and remote cancellation and server-side agent heartbeats are unimplemented. Configured workers preserve remote results that have reached the pending-report file; outcomes lost before persistence remain uncertain. A failed local run-finalization task is logged and retried with short backoff instead of terminating the worker; a run that still cannot be finalized remains for restart recovery.

## Interruption recovery

![Animated local interruption recovery](diagrams/local-recovery-animation.svg)

After restart, the Rust worker marks unfinished Running attempts and their parent runs Interrupted within one transaction. It also handles unreviewed Interrupted rows from a graceful shutdown. If the original run's policy allows RetryOnRestart, its job still exists and is enabled, scheduling is unpaused, and recovery count is zero, the worker inserts a new queued Recovery run with a distinct ID. The original interrupted record remains visible. A second interrupted recovery run is marked for review. Failed and timed-out attempts follow their separate retry policy within the same run and preserve the next retry timestamp.

[Static recovery diagram](diagrams/local-recovery.svg) shows all recovery branches at once.

## Authentication and trust model

| Boundary | Implemented behavior |
| --- | --- |
| Desktop named pipe | Rust pipe rejects remote connections and grants access to administrators, SYSTEM and the dedicated service SID; standalone mode grants the current pipe owner access |
| Desktop command execution | Installed Rust service runs as LocalService with a dedicated service SID; standalone mode runs as the launching account |
| Cadence account sessions | Passwords are salted and derived with asynchronous scrypt; random session tokens are stored as SHA-256 hashes with 30-day expiry, or 12-hour expiry and browser-session cookie when "Keep me signed in" is off |
| Account recovery | Email verification and password reset use single-use hashed tokens (24-hour verify, 1-hour reset); reset revokes all sessions; unverified accounts cannot accept invitations; SMTP delivery falls back to a server outbox log |
| Abuse controls | Login, registration, password reset, verification resend, ingest and agent routes apply in-memory rate limits with 429 responses; expired sessions are cleaned on login |
| Cadence cookie | HttpOnly, SameSite=Lax, Secure when request URL is HTTPS, path / |
| Workspace scope | Membership resolved for selected workspace; permissions from shared role map; workspace path IDs must match the resolved workspace; owner role cannot be changed; seats are enforced at invite creation and acceptance |
| Agent and ingest | x-api-key validated against hashed key, scope and revocation; ingest pre-validates every item and commits accepted runs atomically |
| Secret handling | API keys displayed at creation; list omits hashedKey; profile responses omit password hashes and invite lists omit raw tokens; agent removes execution key from direct job child environment |
| Network alerts | Webhook targets require HTTPS and public IP resolution by default (server and agent), with `ALLOW_PRIVATE_WEBHOOKS=1` only for local testing; the worker sends payloads without the Cadence key |

## Operational security considerations

The desktop pipe permits its authorized callers to submit executable jobs for the worker account. The installed WinForms client requests administrator elevation. Standalone mode uses the current user's authority. Treat all authorized callers as trusted operators of the worker.

Workspace roles that can create or update jobs can configure commands that will execute with the agent account's OS permissions. The worker is not a command sandbox. Use a dedicated execution account with access appropriate to the jobs, and trust workspace users who can configure those jobs. Removing CADENCE_AGENT_KEY from the immediate job environment reduces accidental leakage but is not isolation from same-account processes.

The application currently uses a locally configured SQLite database and has no documented encryption-at-rest requirement. Protect its directory and backups because commands, logs, invitation tokens, targets, user information, and credential hashes may be present. Treat webhook URLs as credentials when the receiver embeds a secret in the URL.

Use HTTPS for remote Cadence traffic. Alert webhook targets require HTTPS and public addresses by default, and the agent resolves and re-checks the target before sending; `ALLOW_PRIVATE_WEBHOOKS=1` disables those checks for local testing only. The HTTP receiver configuration is still reachable from an agent host when a workspace member explicitly configures a public target, so keep alert-creation permissions and agent hosts within the intended trust boundary. Configure `SMTP_URL` with TLS for remote mail and set `NUXT_PUBLIC_APP_URL` so verification and reset links use the canonical origin.

## Known boundaries and maintenance

- The local worker has no sleep wake timer or per-job logged-in-user execution. Connected local workers report outcomes to Cadence, but local definitions cannot be dispatched or edited centrally.
- The web service does not schedule work in the absence of agent polling.
- The Windows agent has a native service installer, local heartbeat and durable pending-result stores. Web worker affinity, renewable leases, server-side agent heartbeats and remote cancellation remain unimplemented.
- The web run log retains only the final attempt; temp files may consume disk while commands run.
- Webhook delivery does not implement signing or automatic retransmission of failed sends.
- Transactional email (verification, password reset, invitations) works through `SMTP_URL` or a local outbox log; alert email delivery, billing payment processing, scheduled retention cleanup, universal run-quota enforcement and silent-job/usage-warning alerts are still incomplete.
- Health reports API and database availability; it does not establish agent health.
- Team queries expose member emails to roles with `member:read`, which is required for member management; audit and invitation metadata follow the same membership policy. Profile updates and invitation lists omit credential fields.
- The repository does not include a comprehensive security audit, a distributed execution proof, deployment TLS setup, or real power-loss validation. The included tests cover specific failure cases documented in [Development and testing](development.md).

## Evidence and validation scope

| Evidence | Verification |
| --- | --- |
| Rust local unit tests | Schedule calculation, atomic slot and claim deduplication, catch-up, pause, retry delay, interruption policy and offline execution |
| Rust graceful stop and abrupt restart tests | Process interruption, offline journal recovery after terminating and restarting a real worker |
| C#–Rust smoke test | Actual named-pipe client, Windows command execution, stdout, failure and retry details, event notifications, pause, restart, deletion, optional read-only legacy import |
| Remote agent restart smoke | Pending remote result replay and Windows process-tree containment against an isolated mock API |
| Web agent smoke | Real web claims, command execution, cron, timeout, retries and webhook delivery against an isolated database and receiver |
| End-to-end connected local reporting | Real configured worker executes a scheduled job during a simulated HTTP outage, survives a deliberately lost acknowledgement and worker restart, replays the result, and creates one mirrored run without duplicate usage |
| Installed Windows service | Real SCM installation, LocalService process execution, administrator IPC, captured output, graceful restart and automatic process crash recovery verified on a Windows test host. Delayed automatic startup registration and denial of non-elevated IPC were checked |
| Windows boot and forced power loss | Actual reboot and power-loss scenarios remain to be verified on an installed test host |

The protocol and persistence code relevant here is located in:

- [Rust desktop IPC and ACL](../agent/src/ipc.rs)
- [Local slot reservation, retry state, recovery and report queue](../agent/src/local.rs)
- [Windows service supervision](../agent/src/service.rs)
- [Web authentication](../web/server/utils/auth.ts)
- [Web agent key authentication](../web/server/utils/agent.ts)
- [Web run claim](../web/server/api/agent/claim.post.ts)
- [Web completion](../web/server/api/agent/complete.post.ts)
- [Local result ingestion](../web/server/api/agent/local-report.post.ts)
- [Rust execution and alert delivery](../agent/src/main.rs)
