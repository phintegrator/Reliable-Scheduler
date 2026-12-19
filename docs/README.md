# Documentation

ReliableScheduler consists of a native C# WinForms client, a durable Rust scheduling service, and the optional Cadence web control plane. The local Rust journal and web workspace database have independent scheduling state.

## Read by role

| Reader | Start here |
| --- | --- |
| First-time operator | [Getting started](getting-started.md) |
| Windows execution client | [Client installation and configuration](client-configuration.md) |
| Developer | [Architecture](architecture.md), [Development and testing](development.md) |
| Windows administrator | [Desktop scheduler](desktop.md), [Operations](operations.md) |
| Web or agent integrator | [Web and Rust agent](web-agent.md), [HTTP API](http-api.md) |
| Database maintainer | [Data model](data-model.md) |
| Reliability or security reviewer | [Reliability and security](reliability-security.md) |
| Automating the Windows service | [Named-pipe IPC](desktop-ipc.md) |

## Diagrams

All diagrams are authored in D2. The SVG exports can be viewed in Markdown without installing the D2 CLI.

| Diagram | Source | Rendered |
| --- | --- | --- |
| System context | [D2](diagrams/system-context.d2) | [SVG](diagrams/system-context.svg) |
| Windows execution client | [D2](diagrams/agent-service.d2) | [SVG](diagrams/agent-service.svg) |
| Desktop scheduling | [D2](diagrams/desktop-run.d2) | [SVG](diagrams/desktop-run.svg) |
| Web run lifecycle | [D2](diagrams/web-run.d2) | [SVG](diagrams/web-run.svg) |
| Web data model | [D2](diagrams/web-data-model.d2) | [SVG](diagrams/web-data-model.svg) |
| Alert delivery | [D2](diagrams/alert-delivery.d2) | [SVG](diagrams/alert-delivery.svg) |

## Component entry points

- [Desktop](../desktop/README.md)
- [Web dashboard](../web/README.md)
- [Rust agent](../agent/README.md)

The documentation describes implemented behavior in the present source, including provider-dependent and unimplemented features. Code and schema definitions are the authoritative implementation references.
