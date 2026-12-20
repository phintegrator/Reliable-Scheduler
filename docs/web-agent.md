# Web dashboard and Rust agent

Cadence is a multi-workspace web control plane for web-managed schedules and monitoring of results from connected local Rust schedulers. Install the Rust worker as the [Windows client service](client-configuration.md) for automatic startup and crash recovery. A workspace can create multiple execution keys and run multiple agents. Any agent holding an execution key for that workspace can claim eligible web jobs. There is no per-agent job affinity.

## Job configuration

| Field | Default and validation |
| --- | --- |
| name | Required, at least two trimmed characters |
| command | Required shell command |
| schedule | Five-field cron, default 0 * * * * |
| timezone | UTC; valid timezone accepted by Intl and Croner |
| workingDir | Optional directory on the agent host |
| timeoutSec | 300; integer from 1 through 86400 |
| retries | 2; additional attempts, integer from 0 through 10 |
| retryDelaySec | 60; integer from 0 through 86400 |
| catchUpPolicy | RUN_ONCE, SKIP or ALWAYS |
| enabled | True |
| projectId | Optional project in the same workspace |
| tags | Array on input; JSON string in database; detail API decodes the array |
| description | Optional string |

A command can be a local script invocation, CLI tool or shell expression. Windows agents use cmd.exe with /D /S /C and raw command quoting. Other hosts use sh -c. The working directory and executable must exist on the actual agent machine. The service API does not verify remote working directories.

Cron examples are five fields in order minute, hour, day of month, month and weekday.

| Expression | Meaning |
| --- | --- |
| * * * * * | Every minute |
| */15 * * * * | Every 15 minutes |
| 0 2 * * * | At 02:00 each day |
| 0 9 * * 1-5 | At 09:00 on weekdays |

The schedule is interpreted in the configured timezone, not the agent's local timezone.

## Run lifecycle

![Web run lifecycle](diagrams/web-run.svg)

1. A signed-in user with run:create posts to the trigger endpoint, which writes a Queued manual run with zero attempts.
2. The agent posts a claim request. The API resolves the workspace from the key, expires past run leases, materializes due schedules, and picks the earliest eligible queued run.
3. A transaction changes the selected run to Running, records startedAt and agentKeyId, and sets leaseUntil. The response contains the job configuration for that run. If none is eligible, it contains run: null.
4. The agent executes attempts serially. It waits the configured delay between failures and stops after success or exhausting the retry budget.
5. The configured agent persists the result to a local pending-run file and reports status, attempts, output, exit code, duration and host. It retries transient completion failures every five seconds and replays a saved result on restart.
6. The API changes the Running row to its terminal result, increments the monthly usage record, and invokes failure-alert logic within the same transaction.

The states are Queued, Running, Success, Failed, Timeout, Skipped and Interrupted. Agent claims exclude jobs already executing via an agent. Manual runs can be claimed even if the job is disabled. Queued scheduled runs of disabled jobs wait until re-enabled. Ingest-managed jobs are excluded.

## Catch-up and leases

Each job has a scheduleCursor. Its first claim uses updatedAt if no cursor exists. Editing schedule, timezone or enabled resets the cursor to the current time. The API uses Croner to find due slots strictly after the cursor.

| Policy | Behavior |
| --- | --- |
| RUN_ONCE | Queue the latest due occurrence only |
| SKIP | Enumerate up to 100 slots per claim; record a Skipped row for each slot at least 60 seconds late, queue newer slots |
| ALWAYS | Enumerate and queue every due slot, up to 100 per job per claim |

The cursor is advanced inside the same transaction as slot creation. Later polls finish processing long backlogs. A run at least 60 seconds late is assigned the CATCH_UP trigger. A current-slot run uses SCHEDULED; user dispatch uses MANUAL.

A claim's lease lasts `(retries + 1) * (timeoutSec + 30) + retries * retryDelaySec + 120` seconds. It is fixed at claim time and is not renewed by a heartbeat. A subsequent claim marks expired Running runs Interrupted. The agent does not automatically reclaim an interrupted run.

## Rust worker behavior

The worker loads URL and key from its private service configuration or CADENCE_URL and CADENCE_AGENT_KEY in foreground mode, builds a reqwest client with a 30-second request timeout and redirects disabled, and derives a host label from COMPUTERNAME or HOSTNAME.

- The polling loop processes at most one run, polls for one alert, then waits five seconds before claiming again.
- Each attempt redirects stdout/stderr to temporary files. It reads up to 20,000 bytes per stream after execution; the database limits stored output to 20,000 characters per stream. Temporary files can grow while a job is running.
- The execution key is removed from the command's environment. The command still runs with the agent account's permissions.
- Timeout and shutdown close a Windows job object to terminate associated processes, or attempt a process-group kill on Unix, then kill the immediate child if needed.
- Exit zero reports SUCCESS; nonzero exit or a startup error reports FAILED; timeout reports TIMEOUT; requested shutdown reports INTERRUPTED.
- The result row includes the final attempt's output and exit code, total number of attempts and elapsed duration including retry delays. There are no separate web attempt rows.
- A rejected claim or permanent 4xx result-report error ends the remote claim loop. A configured connected worker restarts that loop after 15 seconds while the local scheduler continues. An environment-only foreground agent exits on such an error. A 404 completion preserves a rejected report for review; transient network failures are logged and retried.

## Local job monitoring in Cadence

![Local result delivery](diagrams/local-reporting.svg)

The [animated report replay walkthrough](diagrams/local-reporting-animation.svg) illustrates a response lost after Cadence commits the terminal result. The same identity is retried until the worker receives and persists a matching acknowledgement.

The connected Windows service also runs a local SQLite scheduler. Local job definitions are managed through the WinForms client and execute during Cadence outages. The reporting loop checks the configured workspace, binds unassigned terminal records to the target URL and workspace, selects up to 20 pending results for that target, and submits each to `POST /api/agent/local-report`. It waits ten seconds between completed reporting rounds.

- Each local journal has a persistent client UUID. The web API mirrors a local job using workspace, client and job UUIDs and stores a deterministic run ID using the original local run UUID. Mirrored jobs have `enabled=false` and `command=ingested-run`, and the web API rejects attempts to edit or manually trigger them.
- Terminal statuses include Success, Failed, Timeout, Interrupted and Skipped. The web result contains the final recorded output and total attempt count. The detailed attempts and original schedule are available in the local journal.
- The API writes the result, usage and matching alerts in one transaction. Replaying an already-stored run returns its acknowledgment without creating another result or incrementing usage.
- The local result remains pending until an accepted response names the original run ID. The reporting loop uses a 30-second HTTP request timeout. A network or validation failure postpones the round, preserving remaining results; a permanently rejected first report may delay the rest of that target's queue.
- A pending record is bound to its first URL/workspace target. Changing the workspace or URL leaves already-bound unacknowledged records pending for their original target. Local-only mode disables uploads. When enabled later, previously unbound terminal records can be submitted to the selected workspace.

The local reporting connection status and pending result count are visible in the WinForms client. The web dashboard does not receive live local process output, active attempt progress or local schedule edit controls.

## Alerts and notifications

![Alert delivery](diagrams/alert-delivery.svg)

A FAILED or TIMEOUT completion creates in-app notifications for workspace members. RUN_FAILED rules match failures; JOB_TIMEOUT rules match timeouts. The rule can apply to a specific job or every job in a workspace. A threshold above one checks recent consecutive matching terminal statuses for the job, up to the specified threshold.

Webhook rules accept HTTP or HTTPS URLs. Slack targets must be HTTPS URLs with host hooks.slack.com. A rule's threshold must be an integer from 1 to 1000. New email rules and unsupported event types are rejected. Legacy email rules produce an Unavailable delivery record.

A claim marks a pending delivery Sending with a 120-second lease. The worker sends the JSON payload or a Slack text wrapper, without the Cadence key, and reports the actual HTTP response status. A 2xx response becomes Sent. Other statuses or no response become Failed. Expired Sending deliveries become Failed on a later poll. Alert sends are not automatically retried, and webhook payload signing is not implemented.

## External ingest

External schedulers can use a runs:write key to submit single or batched outcomes. The API creates a disabled ingest-managed job for an unknown job name, writes supplied status and output, evaluates failure alerts, and updates monthly run counts. It does not dispatch the submitted command or perform its own verification of external outcomes. Ingest requests create new run rows; no deduplication identifier is implemented.

## Feature boundaries

Workspace membership, roles, invitations, projects, jobs, history, alerts, notifications, usage views and API keys are implemented. Payment-provider checkout and email delivery require integrations. Plan-change attempts return 503 when changing to a different plan. Configured plan limits are enforced in specific creation routes; scheduling quotas and retention cleanup are not universally enforced.

See [HTTP API](http-api.md), [Operations](operations.md), and [Reliability and security](reliability-security.md).
