# HTTP API reference

Cadence exposes JSON endpoints under /api. The default local base URL is http://localhost:3000. Endpoint implementations are in [web/server/api](../web/server/api/).

## Authentication and workspace selection

| Caller | Credential | Scope |
| --- | --- | --- |
| Browser or interactive API client | cadence_session cookie | User's membership and permission |
| Execution agent | x-api-key header | agent:execute |
| Ingest client | x-api-key header | runs:write (or legacy wildcard) |
| Public health client | None | GET /api/health |

For session routes, send x-workspace-id to select a workspace. The backend also accepts the cadence_workspace cookie, then defaults to the first membership if neither is supplied. An inaccessible selected workspace returns 403. Workspace-specific routes validate that the `:id` path segment matches the resolved workspace and return 404 otherwise; set the header to the same workspace as the route. Auth, ingest, and agent routes are rate-limited in memory and return 429 with `Retry-After` when exceeded.

Keys are generated with a cd_live_ prefix. The creation response contains the clear secret once. Store it outside source control. Dashboard GET routes require a session cookie even if a key was created with the jobs:read scope string.

### Roles

| Role | Job access | Run access | Alert access | Team and key access |
| --- | --- | --- | --- | --- |
| OWNER | All | All | All | All |
| ADMIN | All | All | All | Member and key operations; workspace update; billing read |
| MEMBER | Read, create, update | Read | Read, create | Read members and keys |
| VIEWER | Read | Read | Read | Read members and keys |

The [permission map](../web/shared/constants.ts) is authoritative. Certain endpoints require only authentication or membership rather than a named permission, as specified below.

## Endpoint catalog

Paths use :id and :token for path parameters. Body fields are JSON. List endpoints return either arrays or paginated objects, as noted.

### Authentication and account

| Method and path | Body / parameters | Result |
| --- | --- | --- |
| POST /api/auth/register | name, email, password, optional workspaceName | Creates unverified account, owner workspace, membership, free subscription and session; emails a verification link (logged when SMTP is not configured) |
| POST /api/auth/login | email, password, optional remember (default true) | Creates a 30-day session or a 12-hour browser-session cookie when remember is false |
| GET /api/auth/me | Session cookie | User summary (verification and notification preferences) and workspaces including descriptions, or user: null |
| POST /api/auth/logout | Session cookie | Clears session |
| POST /api/auth/verify-email | token | Marks the account email verified; one-time 24-hour token |
| POST /api/auth/resend-verification | Session cookie | Issues and emails another verification token (rate-limited) |
| POST /api/auth/forgot-password | email | Always returns a generic success response; emails a one-hour reset link when the account exists |
| POST /api/auth/reset-password | token, password | Sets a new password, marks email verified, consumes the token and revokes all sessions |
| PATCH /api/profile | name, bio, avatarColor, emailNotifications, digestNotifications, weeklyNotifications, quotaNotifications (all optional) | Updated profile, signed-in user |

Registration requires a name of at least two characters, a valid email and password of at least eight characters. Verification emails and password-reset links are delivered through `SMTP_URL`; without SMTP they are written to the server outbox log. Unverified accounts cannot accept invitations until they verify their email.

### Workspaces and membership

| Method and path | Access | Body / result |
| --- | --- | --- |
| GET /api/workspaces | User | Membership workspace list with job/member counts (empty if guest) |
| POST /api/workspaces | User | name, optional description; new owner workspace |
| PATCH /api/workspaces/:id | workspace:update | name, optional description |
| GET /api/workspaces/:id/members | member:read | Workspace memberships with selected user profile fields |
| PATCH /api/workspaces/:id/members | member:update | userId, role; changes non-owner role |
| DELETE /api/workspaces/:id/members/:userId | member:delete | Removes member; owner and self-removal rejected |
| GET /api/workspaces/:id/invites | member:read | Invitation metadata (email, role, status and expiry; raw tokens omitted) |
| POST /api/workspaces/:id/invites | member:update, owner/admin | email, role; enforces plan seats (including pending invites), emails invitation, returns metadata and one-time URL |
| DELETE /api/workspaces/:id/invites/:inviteId | member:update, owner/admin | Revokes a pending invitation |
| POST /api/invitations/:token | Verified user | Accepts an unused invitation for the user's verified email; existing memberships keep their current role |

Invitation links expire after seven days. Delivery is by the returned link. There is no email-sending provider in this route.

### Projects and jobs

| Method and path | Access | Body / result |
| --- | --- | --- |
| GET /api/projects | Membership | Workspace project array |
| POST /api/projects | job:create | name, optional description and color |
| DELETE /api/projects/:id | job:delete | Removes project; associated jobs become unassigned |
| GET /api/jobs | job:read | jobs, total, page, limit, pages |
| POST /api/jobs | job:create | Job configuration; created Job |
| GET /api/jobs/:id | job:read | Job, project, alerts, recent runs, stats and parsed tags |
| PATCH /api/jobs/:id | job:update | Partial job configuration; updated Job |
| DELETE /api/jobs/:id | job:delete | Deletes job and associated run rows |
| POST /api/jobs/:id/trigger | run:create | Queued run with jobName; no body required |

Job list query parameters are page, limit, search, enabled (true or false), and projectId. Limit is clamped to 1–100. See [Job configuration](web-agent.md#job-configuration) for validation and defaults.

Example creation body:

```json
{
  "name": "heartbeat",
  "description": "Simple agent health test",
  "command": "echo hello",
  "schedule": "*/5 * * * *",
  "timezone": "UTC",
  "timeoutSec": 10,
  "retries": 1,
  "retryDelaySec": 5,
  "catchUpPolicy": "RUN_ONCE",
  "tags": ["demo"],
  "enabled": true
}
```

### Runs, overview and health

| Method and path | Access | Query / result |
| --- | --- | --- |
| GET /api/runs | run:read | page, limit, status, jobId, search, from, to; runs and statusCounts |
| GET /api/runs/:id | run:read | Run with job summary and alert deliveries |
| GET /api/overview | Membership | Job counts, run statistics, chart series, recent activity and plan usage |
| GET /api/audit | Membership | page, limit; logs, total, page, pages |
| GET /api/health | Public | status, version, updatedAt and API/database service results |

Health checks execute a database SELECT 1. They do not verify a connected execution agent or external notification endpoint.

### Alerts and notifications

| Method and path | Access | Body / result |
| --- | --- | --- |
| GET /api/alerts | alert:read | Rule list with job and delivery count |
| POST /api/alerts | alert:create | name, type, channel, target, optional jobId, threshold, enabled |
| PATCH /api/alerts/:id | alert:update | Partial rule configuration |
| DELETE /api/alerts/:id | alert:delete | Deletes rule and its delivery rows |
| GET /api/notifications | User | Up to 40 newest notifications; empty if guest |
| PATCH /api/notifications/:id | User | read (defaults to true); own notification |
| POST /api/notifications/read-all | User | Marks own notifications read |

Supported creation types are RUN_FAILED and JOB_TIMEOUT. RUN_FAILED matches FAILED, TIMEOUT and INTERRUPTED outcomes; JOB_TIMEOUT matches TIMEOUT. Channels are WEBHOOK and SLACK; email returns 503 until a provider is integrated. Threshold ranges from 1 to 1000 and counts consecutive terminal runs whose statuses belong to the rule's failure set; SUCCESS and SKIPPED reset the sequence. Webhook targets must use HTTPS and resolve to public addresses unless `ALLOW_PRIVATE_WEBHOOKS=1` is set for local development. Slack targets must be `https://hooks.slack.com`. Disabling a rule or changing its target/channel marks its pending deliveries FAILED.

Example webhook rule:

```json
{
  "name": "Backup failed",
  "type": "RUN_FAILED",
  "channel": "WEBHOOK",
  "target": "https://example.invalid/alerts",
  "threshold": 1,
  "enabled": true
}
```

Use a real receiver URL in a workspace you operate. The Rust agent sends the payload from its host.

### Keys and billing

| Method and path | Access | Body / result |
| --- | --- | --- |
| GET /api/keys | key:read | Key metadata without hashedKey |
| POST /api/keys | key:create | name, scopes; metadata and one-time secret |
| DELETE /api/keys/:id | key:delete | Revokes key |
| GET /api/billing | billing:read | Current plan, subscription, invoices, usage and projections |
| POST /api/billing/subscribe | billing:read, owner/admin | plan; returns success for current plan, 503 for plan change until payment provider configured |

Accepted new key scope strings are runs:write, runs:write,jobs:read, and agent:execute.

## Agent protocol

Each endpoint requires x-api-key with the agent:execute scope. Claims are state-changing operations. Do not probe them merely to test connectivity on a workspace with production jobs.

| Method and path | Request | Response |
| --- | --- | --- |
| GET /api/agent/status | No body | Workspace ID and name, key ID, key name and execution scope; claims no work |
| POST /api/agent/local-jobs | clientId, host, jobs (id, name, enabled, schedule) | { accepted: true }; refreshes local inventory and agent contact |
| POST /api/agent/claim | No body | { run: null } or run with job configuration |
| POST /api/agent/complete | Final result described below | { status: "SUCCESS" } etc. |
| POST /api/agent/local-report | clientId, host, run (terminal local record) | { accepted: true, runId: original local run UUID } |
| POST /api/agent/delivery-claim | No body | { delivery: null } or delivery with alertRule.target and alertRule.channel |
| POST /api/agent/delivery-complete | id, responseCode (integer 100–599 or null) | { ok: true } |

A claimed run includes id, jobId, workspaceId, scheduledAt and job (command, workingDir, timeoutSec, retries, retryDelaySec, etc.). The returned object is fetched before its status update, so the returned status can still be QUEUED even though the transaction has committed RUNNING.

Completion requires the original claiming key and a run ID. Accepted statuses are SUCCESS, FAILED, TIMEOUT and INTERRUPTED. attempts must be an integer of at least one (zero is allowed for an interrupted run before the first attempt); durationMs is a nonnegative integer. exitCode is stored when integer; otherwise null. Output and host are truncated by the API.

```json
{
  "id": "claimed-run-id",
  "status": "SUCCESS",
  "attempts": 1,
  "durationMs": 42,
  "exitCode": 0,
  "stdout": "hello\n",
  "stderr": "",
  "host": "worker-01"
}
```

A completion for a previously terminal run returns its current status without accumulating usage again. The configured agent preserves a local report for review if the server reports a different terminal status. Delivery completion requires the same claiming key. It marks the row SENT for 2xx and FAILED for other responses or null. Posting again to a terminal delivery does not overwrite its state.

### Local run report

This endpoint is used by configured connected Rust workers for completed local jobs. It accepts `clientId`, `run.id` and `run.jobId` as UUID strings, a nonempty `run.jobName`, safe-integer Unix epoch seconds for `scheduledAt` and `finishedAt`, optional `startedAt`, a terminal status, and an integer `attempts` from 0 through 2147483647. Optional fields include `trigger`, `exitCode`, `stdout`, `stderr`, `detail` and `host`. Output and names are length-limited by the API. Duration is derived from the supplied start and finish timestamps.

```json
{
  "clientId": "c9697499-562d-4cd1-a282-e74e17dcc38f",
  "host": "worker-01",
  "run": {
    "id": "6abb2293-6d92-42d3-9e08-dffa1adce869",
    "jobId": "55fc780f-b846-463e-8fcb-bffbed1b7490",
    "jobName": "Local heartbeat",
    "scheduledAt": 1797638400,
    "startedAt": 1797638400,
    "finishedAt": 1797638402,
    "status": "SUCCESS",
    "trigger": "MANUAL",
    "attempts": 1,
    "exitCode": 0,
    "stdout": "heartbeat",
    "stderr": "",
    "detail": ""
  }
}
```

The response is `{"accepted":true,"runId":"6abb2293-6d92-42d3-9e08-dffa1adce869"}`. Repeating the same workspace/client/run identity returns the same acknowledgment without incrementing usage or creating duplicate alerts. The route mirrors the job as a disabled client-managed monitoring record. Its schedule and execution stay in the local Rust journal; web job update and trigger requests are rejected. See [local reporting](web-agent.md#local-job-monitoring-in-cadence).

## Ingest protocol

POST /api/ingest requires x-api-key with runs:write (or legacy wildcard). It accepts one object or a runs array of 1–500 items.

| Field | Meaning |
| --- | --- |
| jobId or jobName | Required job reference/name. A supplied jobId must belong to the key's workspace |
| status | SUCCESS, FAILED, TIMEOUT, SKIPPED, INTERRUPTED or RUNNING |
| trigger | Optional SCHEDULED, MANUAL, RETRY or CATCH_UP; defaults to SCHEDULED |
| scheduledAt, startedAt, finishedAt | Optional ISO 8601 timestamps; the route supplies current time defaults where applicable |
| exitCode, durationMs, attempts | Optional result metadata; attempts defaults to at least one |
| stdout, stderr, host | Optional text; stored output limited to 20,000 characters, host to 120 |

Example batch:

```json
{
  "runs": [
    {
      "jobName": "backup",
      "status": "FAILED",
      "exitCode": 1,
      "durationMs": 4200,
      "stderr": "external backup returned an error"
    }
  ]
}
```

A typical result has accepted, rejected, ids and workspaceId. Every item is validated before any write: status, trigger, timestamps, integer ranges, and string types are checked; missing job references and invalid items are returned in rejected. Accepted items and their jobs, alerts, notifications and usage write are committed in a single transaction, so an unexpected database error leaves no partial batch. Unknown job names are trimmed, limited to 200 characters and mirrored as disabled ingest-managed jobs; lookup by name is deterministic (oldest first). Repeated ingest payloads create additional records and have no deduplication key.

## Error conventions

The API uses Nitro/H3 createError status codes and status messages. Common codes include 400 (invalid input), 401 (missing/invalid session or ingest key), 402 (plan limit such as seats, projects or alert rules), 403 (permission, unverified email or agent key rejected), 404 (resource absent or workspace path mismatch), 409 (duplicate or consumed invitation), 410 (expired invitation), 429 (rate limit; see `Retry-After`), and 503 (unconfigured provider or plan change). Validate the HTTP response before interpreting the JSON payload.

## Usage and reporting definitions

Monthly run usage, the dashboard quota, and billing all derive from the same source: `Run` rows whose `createdAt` falls inside the current UTC calendar month. `runsThisMonth`, `quota`, and billing `usage.runs` therefore match. Failed usage counts FAILED, TIMEOUT and INTERRUPTED runs in the same window. The 14-day dashboard series is grouped in SQL by UTC day using `scheduledAt`, and average duration excludes rows without a duration. Dashboard reads never depend on the legacy `UsageRecord` table.
