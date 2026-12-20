# ReliableScheduler

ReliableScheduler combines a native C# WinForms client, a Rust execution service and an optional Cadence web control plane. The Rust worker owns local scheduling, execution and recovery independently of the UI.

| Component | Purpose | Language |
| --- | --- | --- |
| [desktop/](desktop/README.md) | Native WinForms job editor, activity, diagnostics and tray controls | C# / .NET |
| [web/](web/README.md) | Cadence dashboard, HTTP API and SQLite database | Nuxt / TypeScript |
| [agent/](agent/README.md) | Local scheduling, execution, recovery, Windows service and optional web reporting | Rust |

## Start on Windows

Run these commands from the repository root.

**Standalone desktop client**

```powershell
.\agent\Launch.cmd
```

To install the Windows service for automatic startup after reboot, run in administrator PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -LocalOnly
```

**Optional web dashboard**

```powershell
powershell -ExecutionPolicy Bypass -File web/scripts/launch.ps1
```

Open http://localhost:3000, sign in or register, and create an **Agent execution** API key under API keys. Registration sends an email-verification link; without `SMTP_URL` configured, the link is printed to the server console as `[cadence mail:outbox]`. Verification is required before accepting workspace invitations. The WinForms desktop client includes the redesigned Fluent-style dashboard, searchable job list, keyboard shortcuts, copyable run details and hardened Cadence setup dialog.

**Rust agent**

On the client machine, open an administrator PowerShell terminal and run:

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -Url 'http://localhost:3000'
```

Paste the workspace execution key when prompted. The Rust service is configured for delayed automatic startup after reboot. See the [client configuration guide](docs/client-configuration.md) for installation, status, reboot verification and maintenance.

The WinForms client communicates with the Rust worker through a local named pipe. Local schedules are stored in the Rust journal and continue during web outages. Connected workers report completed local results to Cadence independently of web claims. Web-managed schedules require a connected agent. The previous C# service remains available for migration and historical recovery, and its database is preserved.

## Distribute the client

```powershell
powershell -ExecutionPolicy Bypass -File agent/scripts/package.ps1
```

Open `agent/dist/ReliableSchedulerClient/ReliableScheduler.Tray.exe`. Keep the Rust agent executable alongside it. The package includes the .NET runtime and does not require either development SDK on the execution machine.

Each component has its own README with its build, test and operating instructions.

## Documentation

Start with the [documentation index](docs/README.md) for architecture, D2 diagrams, deployment guides, API references, data model, reliability behavior and developer workflows.

![System architecture](docs/diagrams/system-context.svg)

The [recovery walkthrough](docs/diagrams/local-recovery-animation.svg) and [report replay walkthrough](docs/diagrams/local-reporting-animation.svg) illustrate two critical restart and network-failure scenarios. Static diagrams are available from the documentation index.
