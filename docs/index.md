# Documentation

LiteBus mediates commands, queries, and events for .NET applications. A mediator routes each message through an ordered pipeline to its handler in the caller process. The inbox, outbox, and saga modules add durable execution, publication, and correlated state when a message has to survive a restart.

Prerequisites: the .NET 10 or .NET 11 SDK and one dependency injection adapter from the [Package and Feature Index](reference/packages.md).

## Why and When to Use

You reach for LiteBus when cross-cutting steps such as validation, authorization, auditing, and idempotency must run in one ordered place for every message instead of at every call site.

You add the inbox when a command must run after the caller returns or after a restart, and you add the outbox when an event must publish after domain data commits. You skip durable modules when in-process mediation meets the requirement, because each durable axis adds a store, a processor, and lease and retry behavior to operate.

## Mental Model

Model each interaction by the reason for the message. A command intends one state change and has exactly one handler. A query reads state and returns one result or a stream of results. An event reports a fact and reaches zero or more handlers.

```text
Caller -> Mediator -> Pipeline -> Handler -> Result
Broker -> Ingress -> Inbox store -> Processor -> Handler
Handler -> Outbox store -> Processor -> Broker or event handlers
```

Per-mediation state such as identity, tenant, and correlation travels in the execution context. Handlers receive scoped dependencies from the dispatch scope, and background work the library starts runs as its own root mediation with a declared identity and cause. See [Execution Context and Identity](mediation/execution-context.md).

## What You Register

You register the mediators first. Durable axes, stores, and transports stay opt-in, so a service references only the packages it runs.

- [Commands](mediation/commands.md), [Queries and Streaming](mediation/queries.md), and [Events](mediation/events.md) each take a dedicated mediator and handler contract, so the reason for a message stays visible at the call site.
- The pipeline runs nine stages in this order: guards, validators, shortcuts, pre-handlers, context loaders, main handler, post-handlers, error handlers, and completion handlers. [The Handler Pipeline](mediation/pipeline.md) defines each stage and the outcome each stage can end with.
- The [Durable Inbox](durable-messaging/inbox.md) accepts commands for later execution under a lease, the [Transactional Outbox](durable-messaging/outbox.md) records events beside domain data and publishes them after commit, and [Sagas](durable-messaging/sagas.md) keep correlated state across dispatches.
- There are five store families: PostgreSQL, Entity Framework Core, SQLite, Marten, and In-Memory. [Storage Adapters](integrations/storage/README.md) maps each family to its inbox, outbox, and saga packages.
- There are five transports: RabbitMQ through AMQP, Apache Kafka, AWS SQS, Azure Service Bus, and In-Memory transport. [Broker Transports](integrations/transports/README.md) covers dispatch and ingress for each broker.
- Ingress concurrency follows `Safety.MaxInFlightMessages` on AMQP, which enforces the configured value, and on Azure Service Bus, which enforces the lower of the configured value and `MaxConcurrentCalls`. Kafka, AWS SQS, and in-memory ingress enforce 1.
- Host startup work, background processors, and diagnostic probes register through the host manifest. See [Hosting, Dependency Injection, and OpenTelemetry](integrations/hosting-and-di.md), [Diagnostics, Health Checks, and Telemetry](operations/diagnostics-and-health.md), and [Roslyn Analyzers](reference/analyzers.md).

## What Durability Costs

Each guarantee holds only with its registration. [Limits and Opt-in Boundaries](reference/limits.md) states each boundary in full.

- Mediation alone persists nothing, so a crash during a handler loses in-process work. Durable delivery needs a store adapter and a running processor on each axis that must survive a restart.
- One transport module is allowed per composition. Registering a second broker transport fails composition with an error naming both modules.
- Saga duplicate suppression covers only the latest applied message. Handlers with external side effects need their own idempotency for older redeliveries.
- Lease visibility follows the database clock on stores that carry one, with request timestamps as the fallback. Clock skew larger than a retry delay changes the retry schedule.
- Envelopes wait in the store until a processor runs on the host, so each enabled axis needs its processor enabled in your deployment.

## Core Vocabulary

Each word below names one thing across these pages. The [Glossary](reference/glossary.md) is the full list.

| Word | Meaning |
| --- | --- |
| Command | One intended state change with exactly one handler. |
| Query | One read with exactly one handler and one result. |
| Event | One reported fact delivered to zero or more handlers. |
| Handler | Class that processes a message or one pipeline stage. |
| Pipeline | Ordered stages around the main handler for one message. |
| Execution context | Per-mediation identity, tenant, and correlation state. |
| Inbox | Store that accepts messages for later execution under a lease. |
| Outbox | Store that records messages for later publication after commit. |
| Envelope | Stored message with contract name, payload, lease, and state. |
| Lease | Temporary row ownership that prevents duplicate concurrent work. |
| Store | Persistence adapter behind an inbox, outbox, or saga role. |
| Transport | Broker adapter that moves envelopes to or from a process. |
| Ingress | Broker consumer that accepts deliveries into the inbox. |
| Dispatcher | Component that executes or publishes a leased envelope. |

## Choose a Page by Task

Pick the row that matches your task.

| Task | Page |
| --- | --- |
| Install LiteBus and send first messages | [Getting Started](getting-started/README.md) |
| Run the runnable sample | [Sample Application](getting-started/sample-application.md) |
| Move from MediatR | [Migrating from MediatR](getting-started/from-mediatr.md) |
| Design commands, queries, or events | [Core Mediation](mediation/README.md) |
| Add authorization, tenancy, or auditing | [Cross-Cutting Policies](policies/README.md) |
| Persist commands or events across restarts | [Durable Messaging](durable-messaging/README.md) |
| Pick a store or broker adapter | [Integrations](integrations/README.md) |
| Operate processors and diagnose faults | [Operations](operations/README.md) |
| Look up a package or limit | [Package and Feature Index](reference/packages.md) |
| Upgrade from an older major | [Migration Guides](migration/README.md) |

## Reading These Pages as Plain Text

These pages follow the [llms.txt convention](https://llmstxt.org) for readers that work better with plain text than with rendered pages. The site root serves `llms.txt` with a one-line description of every page and `llms-full.txt` with the complete text in one document. Append `.md` to any documentation URL to read that page as Markdown source.

## Next

- [Getting Started](getting-started/README.md) to register LiteBus and send your first messages
- [Sample Application](getting-started/sample-application.md) to run the composed sample
- [Architecture Overview](reference/architecture.md) to review module and dependency rules
