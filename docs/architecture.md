# Architecture

![System context](diagrams/system-context.svg)

The Rust worker owns local scheduling and execution as a Windows service or standalone process. The native WinForms client manages it over a local named pipe. Cadence provides an optional web API and workspace data model.

## Repository map

| Path | Responsibility |
| --- | --- |
| [desktop/src/ReliableScheduler.Core](../desktop/src/ReliableScheduler.Core/) | Job and run types, schedule evaluation, serialization and IPC contracts |
| [desktop/src/ReliableScheduler.Service](../desktop/src/ReliableScheduler.Service/) | Legacy C# scheduling engine retained for migration and historical recovery |
| [desktop/src/ReliableScheduler.Tray](../desktop/src/ReliableScheduler.Tray/) | WinForms tray, editor, dashboard and history views |
| [desktop/scripts](../desktop/scripts/) | Install, uninstall, launch, package and live IPC smoke scripts |
| [desktop/tests](../desktop/tests/) | Isolated scheduler reliability checks |
| [web/app](../web/app/) | Nuxt layouts, pages, components, composables and route middleware |
| [web/server/api](../web/server/api/) | File-based HTTP endpoints |
| [web/server/utils](../web/server/utils/) | Session and workspace authorization, Prisma, agent auth and alert/job validation |
| [web/prisma](../web/prisma/) | Database schema and development seed |
| [web/shared](../web/shared/) | Shared roles, plans, status metadata and discriminated values |
| [web/scripts](../web/scripts/) | Database bootstrap, dashboard launcher and integration smoke |
| [agent/src/main.rs](../agent/src/main.rs) | Rust worker supervision, HTTP polling, result reporting and alert delivery |
| [agent/src/local.rs](../agent/src/local.rs) | Durable local job queue, attempts and recovery |
| [agent/src/ipc.rs](../agent/src/ipc.rs) | Administrator-restricted named-pipe command server |
| [agent/scripts](../agent/scripts/) | Windows release build and agent launcher |

## Desktop runtime

The WinForms client sends JSON requests to the Rust named-pipe server. The Rust service owns the SQLite journal, evaluates due schedules approximately once per second, reserves scheduled slots and claims work transactionally. Each execution attempt is recorded before launching its process. Retry delays, pause state, and interrupted-run recovery policy survive restarts. Up to four local jobs can execute concurrently; closing the UI has no effect on the worker.

Standalone mode uses a current-user pipe and journal. Installed services run as LocalService with a dedicated service SID, use delayed automatic startup and accept IPC from administrators and SYSTEM. Legacy definitions are imported disabled for review. Existing legacy history remains in the original journal.

## Execution modes and ownership

| Mode | Local schedules | Cadence claims | Local result reporting | State |
| --- | --- | --- | --- | --- |
| Standalone WinForms client | Yes | None | Disabled | Current-user SQLite journal |
| Installed service with `-LocalOnly` | Yes | None | Disabled | Private ProgramData journal |
| Installed connected service | Yes | Yes | Yes | Private ProgramData journal and pending remote completion file |
| Environment-only foreground agent | None | Yes | None | In-memory remote result handling |

An installed connected service runs three concurrent tasks: local scheduling, web claim execution and local result uploads. Local scheduling has its own concurrency limit of four and remains available during network failure. The remote claim loop executes one web run at a time. The local reporting loop authenticates to the configured workspace independently of remote claims.

![Local reporting flow](diagrams/local-reporting.svg)

Cadence receives the current local job inventory and terminal run records. Inventory mirrors include job names, enabled state and schedule descriptions. The WinForms client remains the editing and dispatch interface for those local definitions. Result records are bound to the configured URL and workspace before submission. The server deduplicates a replay using a workspace, client and run identifier. A local acknowledgement is written only after the server confirms the same run ID.

## Web runtime

Nuxt renders the public site and signed-in dashboard. Nitro handles HTTP routes declared under server/api. The browser uses a session cookie and selected workspace ID. The backend resolves membership and permissions and reads or writes the database through Prisma.

An agent key provides the workspace identity for claim and completion requests. The agent initiates outbound HTTP requests, and the claim endpoint processes due schedules while serving work. Cadence has no independent always-running scheduling loop in the server. A connected agent is therefore required to discover and execute scheduled slots.

A claim transaction updates expired leases, discovers due cron slots, advances the schedule cursor, and marks one eligible queued run as Running. The agent executes the command and posts the final result. Completion stores output, increments usage, and records failure notifications and deliveries. The next agent loop can claim a pending HTTP alert.

## Interfaces and storage ownership

| Interface | Protocol | Identity |
| --- | --- | --- |
| Tray or desktop script to Windows service | One JSON line per named-pipe connection | Windows pipe ACL |
| Browser to Cadence | HTTP(S), JSON and session cookie | User and workspace membership |
| Agent to Cadence | HTTP(S), JSON and x-api-key; claims, completions and local reports | Workspace execution key |
| External scheduler to ingest | HTTP(S), JSON and x-api-key | Workspace ingest key |
| Agent to external alert target | HTTP(S) POST | Configured receiver URL |

Service data is under ProgramData; standalone data is under the current user LocalAppData. The Rust local SQLite journal is the authoritative source for desktop jobs and attempts, including local reporting acknowledgements. Web data follows DATABASE_URL, with a default of web/prisma/cadence.db. The configured agent persists a web-claimed run's final result in `pending-run.json` and replays it on restart. Temporary files hold command output. A crash before a remote result is persisted can strand a leased run until a later claim expires it. The Windows service host manages startup and recovery independently of a user session.

See [Data model](data-model.md) for records and [Reliability and security](reliability-security.md) for guarantees and boundaries.
