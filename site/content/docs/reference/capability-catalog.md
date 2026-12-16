# LiteBus Capability Catalog

LiteBus ships as small packages grouped into feature axes such as mediation, storage, and transport. This catalog is the root index of the capabilities those axes provide. Each entry names one behavior with a stable ID, a maturity tier, its packages, and a link to the page that describes it. It consolidates the per-axis catalogs under `docs/catalog/` without duplicating their full content. Use it for expansion planning, gap analysis, test coverage review, and finding which packages and pages apply to a use case.

The catalog indexes 214 capabilities across 10 axes: 29 analyzers, 16 dispatch, 26 durable core, 16 hosting, 14 ingress, 26 mediator, 18 runtime, 16 saga, 38 storage, and 15 transport.

---

## Purpose

LiteBus ships as granular NuGet packages along concern boundaries. The capability catalog names each shipped (or explicitly planned) behavior with a stable ID, a maturity tier, a package mapping, and a link to the detailed page for that behavior.

Use this catalog when you need to:

- Compare what LiteBus covers today versus what your application must build
- Plan a new adapter, analyzer rule, or axis extension without re-reading every feature guide
- Trace dependencies between axes (for example ingress requires transport and durable storage)
- Prioritize roadmap work from documented coverage gaps

Each axis maintains its own folder with standalone capability files and a README index. Each capability file records its own test coverage (covered, untested, and out-of-scope use cases). This root page synthesizes those folders. The linked axis pages hold the detail.

---

## How to Read

### Capability ID Schema

Every capability has an ID of the form **`axis.slug`**:

| Part | Meaning | Example |
| --- | --- | --- |
| `axis` | Feature area | `mediator`, `storage`, `dispatch` |
| `slug` | Kebab-case behavior name | `inbox-acceptance`, `role.lease` |

Storage role capabilities use dotted slugs (`storage.role.append`). Broker adapters often end their IDs with `-adapter` (`transport.amqp-adapter`). Dispatch inbox and outbox pairs share broker names (`dispatch.inbox.amqp`, `dispatch.outbox.amqp`).

### Maturity Legend

| Tier | Meaning |
| --- | --- |
| **GA** | Production-ready with a stable public contract |
| **Beta** | Shipped, but validate in non-critical paths before enterprise reliance |
| **Extension** | Optional package on top of core axes (for example saga) |
| **Planned** | Documented on [Roadmap](../roadmap/README.md); not shipped |
| **Deprecated** | Still present but superseded; see migration guides |

When a capability spans tiers (for example AMQP ingress GA, Kafka ingress Beta), the master table notes the split.

### References

Each capability links to a file under `docs/catalog/<axis>/`. Axis README pages list the same IDs with local context. Broader narrative guides, such as the architecture, inbox, outbox, and transport guides, remain in `docs/`.

---

## Capability Map

```text
LiteBus capability axes
|
+-- Platform foundation
|     runtime (module graph, registry, mediator engine, contracts, serialization)
|     analyzers (compile-time LB1001-LB1031 rules)
|
+-- In-process mediation
|     mediator (commands, queries, events, pipeline, registration)
|
+-- Durable messaging
|     durable-core (accept/enqueue, processors, semantics, operations, projections)
|     storage (store roles, PostgreSQL/SQLite/EF/InMemory/Marten adapters)
|     dispatch (in-process and broker dispatchers)
|     ingress (broker intake into inbox)
|     saga (correlated inbox state; Extension tier)
|
+-- Integration and operations
      transport (broker-neutral publish/consume)
      hosting (AddLiteBus, manifest, health, management, OpenTelemetry)
```

```mermaid
flowchart TB
  subgraph foundation["Platform foundation"]
    RT[runtime]
    AN[analyzers]
  end
  subgraph mediation["In-process mediation"]
    ME[mediator]
  end
  subgraph durable["Durable messaging"]
    DC[durable-core]
    ST[storage]
    DI[dispatch]
    IN[ingress]
    SG[saga Extension]
  end
  subgraph integration["Integration and operations"]
    TR[transport]
    HO[hosting]
  end
  RT --> ME
  RT --> DC
  ME --> DC
  DC --> ST
  DC --> DI
  DC --> IN
  DC --> SG
  DI --> TR
  IN --> TR
  HO --> RT
  AN -.-> ME
  AN -.-> DC
  AN -.-> DI
```

---

## Master Capability Table

One row per capability. Packages list primary install targets. Transitive abstractions are omitted unless they are the main surface.

### Analyzers (29)

| ID | Name | Axis | Maturity | Summary | Packages | Deep doc |
| --- | --- | --- | --- | --- | --- | --- |
| `analyzers.contract-registration-mismatch` | Contract registration mismatch (LB1030) | analyzers | GA | Warns when a contract registration name or version disagrees with the message type contract attribute | `LiteBus.Analyzers` | [contract-registration.md](../catalog/analyzers/contract-registration.md) |
| `analyzers.cross-assembly-handler-name` | Cross-assembly handler name collision | analyzers | GA | Warns when handler simple names collide across assemblies | `LiteBus.Analyzers` | [cross-assembly-handlers.md](../catalog/analyzers/cross-assembly-handlers.md) |
| `analyzers.definition-mixes-concerns` | Definition mixes concerns (LB1028) | analyzers | GA | Reports an info diagnostic when one definition class declares more than one metadata concern | `LiteBus.Analyzers` | [definition-concerns.md](../catalog/analyzers/definition-concerns.md) |
| `analyzers.domain-event-outbox-decision` | Domain event outbox decision (LB1031) | analyzers | GA | Reports domain events that state no outbox decision while required decisions are on | `LiteBus.Analyzers` | [domain-event-decisions.md](../catalog/analyzers/domain-event-decisions.md) |
| `analyzers.duplicate-command-handler` | Duplicate command handler detection | analyzers | GA | Reports an error when more than one main command handler exists | `LiteBus.Analyzers` | [handler-duplicates.md](../catalog/analyzers/handler-duplicates.md) |
| `analyzers.duplicate-query-handler` | Duplicate query handler detection | analyzers | GA | Reports an error when more than one main query handler exists | `LiteBus.Analyzers` | [handler-duplicates.md](../catalog/analyzers/handler-duplicates.md) |
| `analyzers.explicit-contract-registration` | Explicit contract registration recommendation | analyzers | GA | Recommends module `Register` for attributed durable types | `LiteBus.Analyzers` | [contract-registration.md](../catalog/analyzers/contract-registration.md) |
| `analyzers.external-side-effect-in-command-handler` | External side effect in command handler | analyzers | GA | Warns when a command handler injects an external side-effect type | `LiteBus.Analyzers` | [external-side-effect-in-command-handler.md](../catalog/analyzers/external-side-effect-in-command-handler.md) |
| `analyzers.inbox-result-command-guard` | Inbox accept rejects result commands | analyzers | GA | Reports an error when result commands are scheduled to inbox | `LiteBus.Analyzers` | [inbox-accept-rules.md](../catalog/analyzers/inbox-accept-rules.md) |
| `analyzers.missing-audit-declaration` | Missing audit declaration | analyzers | GA | Warns when command and query types state no audit position | `LiteBus.Analyzers` | [audit-declaration.md](../catalog/analyzers/audit-declaration.md) |
| `analyzers.missing-command-handler` | Missing command handler detection | analyzers | GA | Reports an error when a command type has no handler | `LiteBus.Analyzers` | [handler-coverage.md](../catalog/analyzers/handler-coverage.md) |
| `analyzers.missing-contract-on-handled-type` | Missing contract on handled durable type | analyzers | GA | Warns when handled types lack contract registration | `LiteBus.Analyzers` | [contract-registration.md](../catalog/analyzers/contract-registration.md) |
| `analyzers.missing-declaration` | Missing required declaration | analyzers | GA | Warns when messages state no position on a required declaration | `LiteBus.Analyzers` | [required-declarations.md](../catalog/analyzers/required-declarations.md) |
| `analyzers.missing-query-handler` | Missing query handler detection | analyzers | GA | Reports an error when a query type has no handler | `LiteBus.Analyzers` | [handler-coverage.md](../catalog/analyzers/handler-coverage.md) |
| `analyzers.nested-mediation-in-command-handler` | Nested mediation in command handler | analyzers | GA | Warns when a command handler mediates another message inside its handle method | `LiteBus.Analyzers` | [nested-mediation-in-command-handler.md](../catalog/analyzers/nested-mediation-in-command-handler.md) |
| `analyzers.non-transactional-outbox-in-command-handler` | Non-transactional outbox in command handler (LB1025) | analyzers | GA | Warns when a command handler injects the non-transactional outbox while the compilation configures the transactional one | `LiteBus.Analyzers` | [transactional-outbox-wiring.md](../catalog/analyzers/transactional-outbox-wiring.md) |
| `analyzers.open-generic-handler-shape` | Open generic handler arity check | analyzers | GA | Reports an error on unsupported open generic handler shapes | `LiteBus.Analyzers` | [open-generic-handlers.md](../catalog/analyzers/open-generic-handlers.md) |
| `analyzers.orphan-handler-tag` | Orphan handler tag detection | analyzers | GA | Warns when handler tags are never referenced | `LiteBus.Analyzers` | [handler-tags.md](../catalog/analyzers/handler-tags.md) |
| `analyzers.processor-dispatcher-coupling` | Processor requires dispatcher registration | analyzers | GA | Reports an error when processor is enabled without dispatch | `LiteBus.Analyzers` | [processor-dispatcher-coupling.md](../catalog/analyzers/processor-dispatcher-coupling.md) |
| `analyzers.query-handler-purity` | Query handler side-effect guard | analyzers | GA | Warns when query handlers take event mediator dependencies | `LiteBus.Analyzers` | [query-handler-purity.md](../catalog/analyzers/query-handler-purity.md) |
| `analyzers.reserved-handler-priority` | Reserved handler priority | analyzers | GA | Warns when `[HandlerPriority]` falls inside the range LiteBus reserves | `LiteBus.Analyzers` | [reserved-handler-priority.md](../catalog/analyzers/reserved-handler-priority.md) |
| `analyzers.required-declaration-unresolved` | Required declaration type not found (LB1021) | analyzers | GA | Reports a required declaration type named in configuration that does not resolve in the compilation | `LiteBus.Analyzers` | [required-declarations.md](../catalog/analyzers/required-declarations.md) |
| `analyzers.transactional-ef-interceptor` | Transactional EF requires save interceptor | analyzers | GA | Warns when EF transactional storage lacks interceptor | `LiteBus.Analyzers` | [transactional-ef-interceptor.md](../catalog/analyzers/transactional-ef-interceptor.md) |
| `analyzers.subscriber-name-reused` | Subscriber name reused (LB1027) | analyzers | GA | Warns when two handlers of different messages share one subscriber name | `LiteBus.Analyzers` | [subscriber-names.md](../catalog/analyzers/subscriber-names.md) |
| `analyzers.transactional-inbox-dbcontext` | Transactional inbox requires DbContext | analyzers | GA | Warns when transactional inbox store lacks DbContext | `LiteBus.Analyzers` | [transactional-inbox-wiring.md](../catalog/analyzers/transactional-inbox-wiring.md) |
| `analyzers.transactional-outbox-context` | Transactional outbox context not configured (LB1026) | analyzers | GA | Reports a transactional outbox dependency for a context no outbox storage call in the compilation configures | `LiteBus.Analyzers` | [transactional-outbox-wiring.md](../catalog/analyzers/transactional-outbox-wiring.md) |
| `analyzers.transactional-outbox-dbcontext` | Transactional outbox requires DbContext | analyzers | GA | Warns when transactional outbox store lacks DbContext | `LiteBus.Analyzers` | [transactional-outbox-wiring.md](../catalog/analyzers/transactional-outbox-wiring.md) |
| `analyzers.untyped-shortcut-on-result-message` | Untyped shortcut on a result message | analyzers | GA | Warns on untyped shortcuts for messages that produce a result | `LiteBus.Analyzers` | [shortcut-contracts.md](../catalog/analyzers/shortcut-contracts.md) |
| `analyzers.unattributed-contract-in-registered-assembly` | Unattributed contract in registered assembly (LB1029) | analyzers | GA | Reports durable types without a contract attribute in an assembly that declares where its contracts are registered | `LiteBus.Analyzers` | [contract-registration.md](../catalog/analyzers/contract-registration.md) |

### Dispatch (16)

| ID | Name | Axis | Maturity | Summary | Packages | Deep doc |
| --- | --- | --- | --- | --- | --- | --- |
| `dispatch.inbox.amqp` | Inbox AMQP dispatch | dispatch | GA | Publish leased inbox envelopes to RabbitMQ | `LiteBus.Inbox.Dispatch.Amqp` | [inbox-amqp.md](../catalog/dispatch/inbox-amqp.md) |
| `dispatch.inbox.aws-sqs` | Inbox AWS SQS dispatch | dispatch | GA | Publish leased inbox envelopes to SQS | `LiteBus.Inbox.Dispatch.AwsSqs` | [inbox-aws-sqs.md](../catalog/dispatch/inbox-aws-sqs.md) |
| `dispatch.inbox.azure-service-bus` | Inbox Azure Service Bus dispatch | dispatch | GA | Publish leased inbox envelopes to Azure Service Bus | `LiteBus.Inbox.Dispatch.AzureServiceBus` | [inbox-azure-service-bus.md](../catalog/dispatch/inbox-azure-service-bus.md) |
| `dispatch.inbox.in-process` | Inbox in-process command dispatch | dispatch | GA | Run leased inbox commands through local command mediator | `LiteBus.Inbox.Dispatch.InProcess` | [inbox-in-process.md](../catalog/dispatch/inbox-in-process.md) |
| `dispatch.inbox.inmemory` | Inbox InMemory transport dispatch | dispatch | GA | Publish leased inbox envelopes to in-memory transport | `LiteBus.Inbox.Dispatch.InMemory` | [inbox-inmemory.md](../catalog/dispatch/inbox-inmemory.md) |
| `dispatch.inbox.kafka` | Inbox Kafka dispatch | dispatch | GA | Publish leased inbox envelopes to Kafka | `LiteBus.Inbox.Dispatch.Kafka` | [inbox-kafka.md](../catalog/dispatch/inbox-kafka.md) |
| `dispatch.outbox.amqp` | Outbox AMQP dispatch | dispatch | GA | Publish leased outbox events to RabbitMQ | `LiteBus.Outbox.Dispatch.Amqp` | [outbox-amqp.md](../catalog/dispatch/outbox-amqp.md) |
| `dispatch.outbox.aws-sqs` | Outbox AWS SQS dispatch | dispatch | GA | Publish leased outbox events to SQS | `LiteBus.Outbox.Dispatch.AwsSqs` | [outbox-aws-sqs.md](../catalog/dispatch/outbox-aws-sqs.md) |
| `dispatch.outbox.azure-service-bus` | Outbox Azure Service Bus dispatch | dispatch | GA | Publish leased outbox events to Azure Service Bus | `LiteBus.Outbox.Dispatch.AzureServiceBus` | [outbox-azure-service-bus.md](../catalog/dispatch/outbox-azure-service-bus.md) |
| `dispatch.outbox.in-process` | Outbox in-process event dispatch | dispatch | GA | Replay leased outbox events to local event mediator | `LiteBus.Outbox.Dispatch.InProcess` | [outbox-in-process.md](../catalog/dispatch/outbox-in-process.md) |
| `dispatch.outbox.inmemory` | Outbox InMemory transport dispatch | dispatch | GA | Publish leased outbox events to in-memory transport | `LiteBus.Outbox.Dispatch.InMemory` | [outbox-inmemory.md](../catalog/dispatch/outbox-inmemory.md) |
| `dispatch.outbox.kafka` | Outbox Kafka dispatch | dispatch | GA | Publish leased outbox events to Kafka | `LiteBus.Outbox.Dispatch.Kafka` | [outbox-kafka.md](../catalog/dispatch/outbox-kafka.md) |
| `dispatch.processor-coupling` | Processor pipeline coupling | dispatch | GA | Processor success or failure driven by dispatcher exceptions | `LiteBus.Inbox`, `LiteBus.Outbox` | [processor-coupling.md](../catalog/dispatch/processor-coupling.md) |
| `dispatch.registration` | Dispatcher registration | dispatch | GA | Exactly one dispatcher per inbox or outbox module | `LiteBus.Inbox.Dispatch`, `LiteBus.Outbox.Dispatch` | [registration.md](../catalog/dispatch/registration.md) |
| `dispatch.transport-core` | Shared transport dispatchers | dispatch | GA | Broker-neutral inbox and outbox transport dispatch implementations | `LiteBus.Inbox.Dispatch`, `LiteBus.Outbox.Dispatch` | [transport-core.md](../catalog/dispatch/transport-core.md) |
| `dispatch.transport-envelope-mapping` | Envelope-to-wire header mapping | dispatch | GA | Copy durable metadata to canonical transport headers on publish | `LiteBus.Inbox.Dispatch`, `LiteBus.Outbox.Dispatch` | [transport-envelope-mapping.md](../catalog/dispatch/transport-envelope-mapping.md) |

### Durable Core (26)

| ID | Name | Axis | Maturity | Summary | Packages | Deep doc |
| --- | --- | --- | --- | --- | --- | --- |
| `durable-core.ambient-trace` | Ambient trace opt-ins | durable-core | GA | Stamp the ambient trace onto envelopes accepted or enqueued without an explicit trace | `LiteBus.Inbox`, `LiteBus.Outbox` | [Inbox](../reliable-messaging/inbox.md#ambient-trace-opt-in), [Outbox](../reliable-messaging/outbox.md#ambient-trace-option) |
| `durable-core.command-inbox-patterns` | Command-inbox patterns | durable-core | GA | Explicit patterns for accepting commands at the edge for deferred execution | `LiteBus.Inbox` | [command-inbox-patterns.md](../catalog/durable-core/command-inbox-patterns.md) |
| `durable-core.domain-events-unit-of-work` | Domain events and unit of work | durable-core | GA | Collect domain events and enqueue them in the outbox within one unit of work | `LiteBus.Outbox` | [domain-events-unit-of-work.md](../catalog/durable-core/domain-events-unit-of-work.md) |
| `durable-core.domain-event-staging` | Domain event staging | durable-core | GA | Drain a scoped collector into the transactional outbox before the unit-of-work commit | `LiteBus.Outbox` | [Outbox](../reliable-messaging/outbox.md#domain-event-staging) |
| `durable-core.durable-dispatch` | Durable dispatch | durable-core | GA | Processor-driven side effects through registered dispatchers | `LiteBus.Inbox`, `LiteBus.Outbox` | [durable-dispatch.md](../catalog/durable-core/durable-dispatch.md) |
| `durable-core.durable-storage` | Durable storage | durable-core | GA | Persisted inbox and outbox envelope model | `LiteBus.Inbox`, `LiteBus.Outbox` | [durable-storage.md](../catalog/durable-core/durable-storage.md) |
| `durable-core.envelope-lifecycle` | Envelope lifecycle | durable-core | GA | Pending, processing, completed, failed, dead-letter states | `LiteBus.Inbox.Abstractions`, `LiteBus.Outbox.Abstractions` | [envelope-lifecycle.md](../catalog/durable-core/envelope-lifecycle.md) |
| `durable-core.idempotency` | Acceptance idempotency | durable-core | GA | Deduplication at accept or enqueue using idempotency keys | `LiteBus.Inbox`, `LiteBus.Outbox` | [idempotency.md](../catalog/durable-core/idempotency.md) |
| `durable-core.inbox-acceptance` | Inbox acceptance | durable-core | GA | Accept commands into durable storage without handler results | `LiteBus.Inbox` | [inbox-acceptance.md](../catalog/durable-core/inbox-acceptance.md) |
| `durable-core.inbox-ingress` | Inbox ingress | durable-core | GA / Beta | Broker intake into inbox (AMQP GA, Kafka, SQS, and Azure Beta) | `LiteBus.Inbox.Ingress.*` | [inbox-ingress.md](../catalog/durable-core/inbox-ingress.md) |
| `durable-core.inbox-processor` | Inbox processor | durable-core | GA | Background lease, dispatch, and terminal persistence for inbox | `LiteBus.Inbox` | [inbox-processor.md](../catalog/durable-core/inbox-processor.md) |
| `durable-core.lease-retry-dead-letter` | Lease, retry, and dead letter | durable-core | GA | Visibility delays, lease reclaim, operator requeue | `LiteBus.Inbox`, `LiteBus.Outbox` | [lease-retry-dead-letter.md](../catalog/durable-core/lease-retry-dead-letter.md) |
| `durable-core.message-contracts` | Durable message contracts | durable-core | GA | Stable contract name and version on persisted payloads | `LiteBus.Messaging.Abstractions` | [message-contracts.md](../catalog/durable-core/message-contracts.md) |
| `durable-core.operations-management` | Operations and management | durable-core | GA | Query, purge, requeue, processor control APIs | `LiteBus.Inbox`, `LiteBus.Outbox` | [operations-management.md](../catalog/durable-core/operations-management.md) |
| `durable-core.outbox-enqueue` | Outbox enqueue | durable-core | GA | Enqueue integration events for later publication | `LiteBus.Outbox` | [outbox-enqueue.md](../catalog/durable-core/outbox-enqueue.md) |
| `durable-core.outbox-immediate-dispatch` | Outbox immediate dispatch | durable-core | GA | Dispatch staged envelopes right after the unit-of-work commit, with the outbox processor as fallback | `LiteBus.Outbox` | [outbox-immediate-dispatch.md](../catalog/durable-core/outbox-immediate-dispatch.md) |
| `durable-core.outbox-per-handler-delivery` | Per-handler outbox delivery | durable-core | GA | Write one envelope per subscribed handler so each reaction retries alone | `LiteBus.Outbox` | [Outbox](../reliable-messaging/outbox.md#per-handler-delivery) |
| `durable-core.outbox-processor` | Outbox processor | durable-core | GA | Background lease, dispatch, and terminal persistence for outbox | `LiteBus.Outbox` | [outbox-processor.md](../catalog/durable-core/outbox-processor.md) |
| `durable-core.payload-encryption` | Payload encryption at rest | durable-core | GA | Optional encryptor for stored message bodies | `LiteBus.Inbox`, `LiteBus.Outbox` | [payload-encryption.md](../catalog/durable-core/payload-encryption.md) |
| `durable-core.processor-hooks` | Processor envelope hooks | durable-core | GA / Extension | Hooks before and after dispatch (saga uses the Extension path) | `LiteBus.DurableMessaging.Abstractions`, `LiteBus.Saga` | [processor-hooks.md](../catalog/durable-core/processor-hooks.md) |
| `durable-core.projections` | Read-model projections | durable-core | GA | Project events into versioned read models with per-handler writes | `LiteBus.Projections`, `LiteBus.Projections.Abstractions` | [Projections](../reliable-messaging/projections.md) |
| `durable-core.projection-storage` | Projection storage adapters | durable-core | GA | Store projection state and processed events on Entity Framework Core or Marten | `LiteBus.Projections.Storage.EntityFrameworkCore`, `LiteBus.Projections.Storage.Marten` | [Projections](../reliable-messaging/projections.md) |
| `durable-core.reliable-messaging-semantics` | Reliable messaging semantics | durable-core | GA | At-least-once delivery guarantees and crash windows | `LiteBus.Inbox`, `LiteBus.Outbox` | [reliable-messaging-semantics.md](../catalog/durable-core/reliable-messaging-semantics.md) |
| `durable-core.scheduling-metadata` | Scheduling and visibility metadata | durable-core | GA | Delayed visibility and scheduled execution on accept or enqueue | `LiteBus.Inbox.Abstractions`, `LiteBus.Outbox.Abstractions` | [scheduling-metadata.md](../catalog/durable-core/scheduling-metadata.md) |
| `durable-core.tenant-scoping` | Tenant scoping | durable-core | GA | Tenant metadata on envelopes and processor isolation | `LiteBus.Inbox`, `LiteBus.Outbox` | [tenant-scoping.md](../catalog/durable-core/tenant-scoping.md) |
| `durable-core.transactional-writes` | Transactional inbox/outbox writes | durable-core | GA | Atomic domain and messaging rows in one transaction | `LiteBus.Inbox`, `LiteBus.Outbox` | [transactional-writes.md](../catalog/durable-core/transactional-writes.md) |

### Hosting (16)

| ID | Name | Axis | Maturity | Summary | Packages | Deep doc |
| --- | --- | --- | --- | --- | --- | --- |
| `hosting.add-lite-bus-autofac` | AddLiteBus (Autofac) | hosting | GA | Compose LiteBus modules through Autofac container builder | `LiteBus.Runtime.Extensions.Autofac` | [add-lite-bus-autofac.md](../catalog/hosting/add-lite-bus-autofac.md) |
| `hosting.add-lite-bus-microsoft-di` | AddLiteBus (Microsoft DI) | hosting | GA | Compose LiteBus modules through `IServiceCollection` | `LiteBus.Runtime.Extensions.Microsoft.DependencyInjection` | [add-lite-bus-microsoft-di.md](../catalog/hosting/add-lite-bus-microsoft-di.md) |
| `hosting.aspnet-health-checks` | ASP.NET Core health checks | hosting | GA | Map manifest diagnostic probes to health checks | `LiteBus.Extensions.Diagnostics.HealthChecks` | [aspnet-health-checks.md](../catalog/hosting/aspnet-health-checks.md) |
| `hosting.aspnet-idempotency-key-filter` | ASP.NET Core Idempotency-Key filter | hosting | GA | Key endpoint commands by the `Idempotency-Key` header and map refusals to HTTP responses | `LiteBus.Extensions.AspNetCore` | [ASP.NET Core idempotency key](../integrations/aspnetcore-idempotency-key.md) |
| `hosting.aspnet-management-endpoints` | ASP.NET Core management endpoints | hosting | GA | Operator HTTP APIs for messages and processor control | `LiteBus.Extensions.AspNetCore` | [aspnet-management-endpoints.md](../catalog/hosting/aspnet-management-endpoints.md) |
| `hosting.autofac-hosting-bridge` | Autofac hosting bridge | hosting | GA | Register orchestrator and probes for Autofac hosts | `LiteBus.Runtime.Extensions.Autofac.Hosting` | [autofac-hosting-bridge.md](../catalog/hosting/autofac-hosting-bridge.md) |
| `hosting.background-services` | Long-running background services | hosting | GA | Manifest registration for processor and ingress loops | `LiteBus.Runtime.Abstractions` | [background-services.md](../catalog/hosting/background-services.md) |
| `hosting.diagnostic-probes` | Framework-neutral diagnostic probes | hosting | GA | `IDiagnosticCheck` contract for readiness probes | `LiteBus.Runtime.Abstractions` | [diagnostic-probes.md](../catalog/hosting/diagnostic-probes.md) |
| `hosting.generic-host-orchestrator` | Generic host orchestrator | hosting | GA | Single orchestrator runs startup tasks then background loops | `LiteBus.Runtime.Extensions.Hosting` | [generic-host-orchestrator.md](../catalog/hosting/generic-host-orchestrator.md) |
| `hosting.host-manifest` | Host manifest snapshot | hosting | GA | Frozen manifest of tasks, services, and probes after compose | `LiteBus.Runtime.Abstractions` | [host-manifest.md](../catalog/hosting/host-manifest.md) |
| `hosting.manual-host-execution` | Manual startup and loop execution | hosting | GA | Run startup tasks or background services without a full host | `LiteBus.Runtime.Extensions.Hosting` | [manual-host-execution.md](../catalog/hosting/manual-host-execution.md) |
| `hosting.microsoft-hosting-bridge` | Microsoft DI hosting bridge | hosting | GA | Register orchestrator and probes for generic host | `LiteBus.Runtime.Extensions.Microsoft.Hosting` | [microsoft-hosting-bridge.md](../catalog/hosting/microsoft-hosting-bridge.md) |
| `hosting.opentelemetry-inbox` | Inbox OpenTelemetry registration | hosting | GA | Register inbox meters and trace sources for OTLP export | `LiteBus.Inbox.Extensions.OpenTelemetry` | [opentelemetry-inbox.md](../catalog/hosting/opentelemetry-inbox.md) |
| `hosting.opentelemetry-outbox` | Outbox OpenTelemetry registration | hosting | GA | Register outbox meters and trace sources for OTLP export | `LiteBus.Outbox.Extensions.OpenTelemetry` | [opentelemetry-outbox.md](../catalog/hosting/opentelemetry-outbox.md) |
| `hosting.opentelemetry-transport` | Transport OpenTelemetry registration | hosting | GA | Register transport meters and trace sources | `LiteBus.Transport.Extensions.OpenTelemetry` | [opentelemetry-transport.md](../catalog/hosting/opentelemetry-transport.md) |
| `hosting.startup-tasks` | One-shot startup tasks | hosting | GA | Sequential tasks before background services start | `LiteBus.Runtime.Abstractions` | [startup-tasks.md](../catalog/hosting/startup-tasks.md) |

### Ingress (14)

| ID | Name | Axis | Maturity | Summary | Packages | Deep doc |
| --- | --- | --- | --- | --- | --- | --- |
| `ingress.ack-policy` | Requeue and discard policy | ingress | GA | Map store failures to broker requeue or discard | `LiteBus.Inbox.Ingress` | [ack-policy.md](../catalog/ingress/ack-policy.md) |
| `ingress.amqp` | AMQP inbox ingress | ingress | GA | Consume RabbitMQ deliveries into inbox accept | `LiteBus.Inbox.Ingress.Amqp` | [amqp.md](../catalog/ingress/amqp.md) |
| `ingress.aws-sqs` | AWS SQS inbox ingress | ingress | Beta | Consume SQS messages into inbox accept | `LiteBus.Inbox.Ingress.AwsSqs` | [aws-sqs.md](../catalog/ingress/aws-sqs.md) |
| `ingress.azure-service-bus` | Azure Service Bus inbox ingress | ingress | Beta | Consume Service Bus messages into inbox accept | `LiteBus.Inbox.Ingress.AzureServiceBus` | [azure-service-bus.md](../catalog/ingress/azure-service-bus.md) |
| `ingress.batch-accept` | Batch inbox accept buffering | ingress | GA | Buffer deliveries and flush through `AcceptBatchAsync` | `LiteBus.Inbox.Ingress` | [batch-accept.md](../catalog/ingress/batch-accept.md) |
| `ingress.header-mapping` | Wire header to accept metadata | ingress | GA | Map broker headers to idempotency, tenant, trace | `LiteBus.Inbox.Ingress` | [header-mapping.md](../catalog/ingress/header-mapping.md) |
| `ingress.host-loop` | Host loop and consumer enablement | ingress | GA | Enable or disable background consume loop | `LiteBus.Inbox.Ingress` | [host-loop.md](../catalog/ingress/host-loop.md) |
| `ingress.inmemory` | In-memory inbox ingress | ingress | GA | Test ingress without external broker | `LiteBus.Inbox.Ingress.InMemory` | [inmemory.md](../catalog/ingress/inmemory.md) |
| `ingress.kafka` | Kafka inbox ingress | ingress | Beta | Consume Kafka records into inbox accept | `LiteBus.Inbox.Ingress.Kafka` | [kafka.md](../catalog/ingress/kafka.md) |
| `ingress.registration` | Inbox ingress registration | ingress | GA | Register ingress as inbox composite child module | `LiteBus.Inbox.Ingress` | [registration.md](../catalog/ingress/registration.md) |
| `ingress.safety-options` | Ingress safety and authorization options | ingress | GA | Trusted headers and pre-accept authorization hook | `LiteBus.Inbox.Ingress` | [safety-options.md](../catalog/ingress/safety-options.md) |
| `ingress.telemetry` | Ingress OpenTelemetry metrics | ingress | GA | Ingress-specific meters including ack-after-accept failures | `LiteBus.Inbox.Ingress` | [telemetry.md](../catalog/ingress/telemetry.md) |
| `ingress.transport-consumer` | Ingress background consumer loop | ingress | GA | Long-running broker subscription into accept handler | `LiteBus.Inbox.Ingress` | [transport-consumer.md](../catalog/ingress/transport-consumer.md) |
| `ingress.transport-handler` | Transport-to-inbox accept handler | ingress | GA | Deserialize delivery and call `IInbox.AcceptAsync` | `LiteBus.Inbox.Ingress` | [transport-handler.md](../catalog/ingress/transport-handler.md) |

### Mediator (26)

| ID | Name | Axis | Maturity | Summary | Packages | Deep doc |
| --- | --- | --- | --- | --- | --- | --- |
| `mediator.commands` | Commands | mediator | GA | State-changing messages with exactly one main handler | `LiteBus.Commands` | [commands.md](../catalog/mediator/commands.md) |
| `mediator.command-batches` | Command batches | mediator | GA | Send several commands in one scope with one unit-of-work commit, rolling back on the first failure | `LiteBus.Commands`, `LiteBus.Commands.Abstractions`, `LiteBus.Testing.Mediation` | [command-batches.md](../catalog/mediator/command-batches.md) |
| `mediator.events` | Events | mediator | GA | Publish facts to zero or many handlers | `LiteBus.Events` | [events.md](../catalog/mediator/events.md) |
| `mediator.execution-context` | Execution context | mediator | GA | Share state, suppress post-handlers, and override results within one call | `LiteBus.Messaging.Abstractions` | [execution-context.md](../catalog/mediator/execution-context.md) |
| `mediator.fault-refusal-classification` | Fault refusal classification | mediator | GA | Turn a recognized fault from any stage into a typed refusal | `LiteBus.Messaging`, `LiteBus.Storage.PostgreSql` | [The handler pipeline](../concepts/handler-pipeline.md#turning-faults-into-refusals) |
| `mediator.generic-messages` | Generic messages | mediator | GA | Parameterized messages and handlers by entity type | `LiteBus.Commands`, `LiteBus.Queries` | [generic-messages-and-handlers.md](../catalog/mediator/generic-messages-and-handlers.md) |
| `mediator.handler-filtering` | Handler filtering | mediator | GA | Select handlers per call with tags and predicates | `LiteBus.Messaging` | [handler-filtering.md](../catalog/mediator/handler-filtering.md) |
| `mediator.handler-pipeline` | Handler pipeline | mediator | GA | Pre, main, post, error, and completion stages shared by all kinds | `LiteBus.Messaging` | [handler-pipeline.md](../catalog/mediator/handler-pipeline.md) |
| `mediator.holds` | Holds | mediator | GA | Declare shared or exclusive holds a message acquires before its handler and releases after the unit of work | `LiteBus.Messaging`, `LiteBus.Storage.PostgreSql` | [Holds](../concepts/holds.md) |
| `mediator.inbound-parsing` | Inbound parsing | mediator | GA | Parse a raw message once in the validation stage and hand handlers a strongly-typed payload | `LiteBus.Messaging.Abstractions`, `LiteBus.Commands.Abstractions`, `LiteBus.Queries.Abstractions`, `LiteBus.Events.Abstractions` | [Inbound parsing](../concepts/inbound-parsing.md) |
| `mediator.auditing` | Audit trail | mediator | GA | Audit records at the boundary on every outcome | `LiteBus.Auditing.Abstractions`, `LiteBus.Auditing`, `LiteBus.Commands`, `LiteBus.Queries` | [auditing.md](../catalog/mediator/auditing.md) |
| `mediator.audit-selectors` | Audit target and reason selectors | mediator | GA | Project audit target and reason from the message when the handler pushed none through the scope | `LiteBus.Auditing.Abstractions` | [Auditing](../concepts/auditing.md#declaring-what-the-message-already-knows) |
| `mediator.authorization-declarations` | Authorization declarations and guards | mediator | GA | Declare a per-message authorization position enforced by one guard | `LiteBus.Messaging.Abstractions` | [Authorization declarations](../concepts/authorization-declarations.md) |
| `mediator.message-definitions` | Message definitions | mediator | GA | Declarative per-message metadata read by pipeline stages | `LiteBus.Messaging` | [message-definitions.md](../catalog/mediator/message-definitions.md) |
| `mediator.handler-priority` | Handler priority | mediator | GA | Order handlers within a pipeline stage | `LiteBus.Messaging` | [handler-priority.md](../catalog/mediator/handler-priority.md) |
| `mediator.in-process-idempotency` | In-process idempotency | mediator | GA | Claim idempotency keys before the handler runs and answer repeats without running it | `LiteBus.Commands`, `LiteBus.Messaging` | [In-process idempotency](../concepts/idempotency.md) |
| `mediator.mediation-harness` | Mediation test harness | mediator | GA | Run one message's pipeline over handler instances without a host | `LiteBus.Testing.Mediation` | [Testing](../testing/README.md#testing-one-messages-pipeline) |
| `mediator.mediation-settings` | Mediation settings | mediator | GA | Per-invocation routing, execution, and context items | `LiteBus.Commands.Abstractions`, `LiteBus.Queries.Abstractions`, `LiteBus.Events.Abstractions` | [mediation-settings.md](../catalog/mediator/mediation-settings.md) |
| `mediator.module-registration` | Module registration | mediator | GA | Register messages and handlers through module builders | `LiteBus.Messaging`, semantic modules | [module-registration.md](../catalog/mediator/module-registration.md) |
| `mediator.open-generic-handlers` | Open generic handlers | mediator | GA | One handler class closed for every matching message | `LiteBus.Messaging` | [open-generic-handlers.md](../catalog/mediator/open-generic-handlers.md) |
| `mediator.polymorphic-dispatch` | Polymorphic dispatch | mediator | GA | Target base types or interfaces for pipeline handlers | `LiteBus.Messaging` | [polymorphic-dispatch.md](../catalog/mediator/polymorphic-dispatch.md) |
| `mediator.recurring-commands` | Recurring commands | mediator | GA | Send one command, or one batch from a source, on a fixed interval through `CommandModuleBuilder.AddRecurring` and `AddRecurringBatch` | `LiteBus.Commands.Recurring` | [recurring-commands.md](../catalog/mediator/recurring-commands.md) |
| `mediator.recurring-single-flight-lease` | Recurring single-flight lease | mediator | GA | Run a recurring pass on at most one replica through a named lease | `LiteBus.Commands.Recurring.Storage.PostgreSql`, `LiteBus.Commands.Recurring.Storage.Sqlite`, `LiteBus.Commands.Recurring.Storage.EntityFrameworkCore` | [Recurring commands](../integrations/recurring-commands.md#running-on-several-replicas) |
| `mediator.shortcut-denial` | Shortcut denial | mediator | GA | Deny a message at the shortcut stage when only that stage can decide | `LiteBus.Messaging.Abstractions` | [The handler pipeline](../concepts/handler-pipeline.md#shortcut-contracts) |
| `mediator.unit-of-work-commit` | Unit-of-work commit | mediator | GA | Commit staged work from a completion handler after a successful mediation | `LiteBus.Messaging.Abstractions`, `LiteBus.Commands`, `LiteBus.Queries` | [Domain events and unit of work](../reliable-messaging/domain-events-and-unit-of-work.md#command-pipeline-boundary) |
| `mediator.queries` | Queries | mediator | GA | Read state with one handler, and stream large sets | `LiteBus.Queries` | [queries.md](../catalog/mediator/queries.md) |

### Runtime (18)

| ID | Name | Axis | Maturity | Summary | Packages | Deep doc |
| --- | --- | --- | --- | --- | --- | --- |
| `runtime.composite-modules` | Composite parent/child modules | runtime | GA | Expand child modules during parent `Register()` | `LiteBus.Runtime` | [composite-modules.md](../catalog/runtime/composite-modules.md) |
| `runtime.contract-registry` | Message contract registry | runtime | GA | Stable contract name and version for persisted payloads | `LiteBus.Messaging` | [contract-registry.md](../catalog/runtime/contract-registry.md) |
| `runtime.dependency-registry` | Container-neutral dependency registry | runtime | GA | Register services without host framework references | `LiteBus.Runtime` | [dependency-registry.md](../catalog/runtime/dependency-registry.md) |
| `runtime.dispatch-scopes` | Per-mediation DI scopes | runtime | GA | Isolated scoped services per mediation call | `LiteBus.Messaging` | [dispatch-scopes.md](../catalog/runtime/dispatch-scopes.md) |
| `runtime.handler-descriptors` | Handler descriptor model | runtime | GA | Metadata for handler type, stage, priority, and tags | `LiteBus.Messaging` | [handler-descriptors.md](../catalog/runtime/handler-descriptors.md) |
| `runtime.litebus-builder` | Composition builder surface | runtime | GA | Package-neutral `ILiteBusBuilder.Modules` and package-owned feature extensions | `LiteBus.Runtime.Abstractions`, `LiteBus.Runtime` | [litebus-builder.md](../catalog/runtime/litebus-builder.md) |
| `runtime.mediation-strategies` | Pluggable mediation strategies | runtime | GA | Single-handler and broadcast execution strategies | `LiteBus.Messaging` | [mediation-strategies.md](../catalog/runtime/mediation-strategies.md) |
| `runtime.message-mediator` | Core message mediator | runtime | GA | Engine behind semantic command, query, and event mediators | `LiteBus.Messaging` | [message-mediator.md](../catalog/runtime/message-mediator.md) |
| `runtime.message-module` | Foundational messaging module | runtime | GA | Creates shared message registry at compose time | `LiteBus.Messaging` | [message-module.md](../catalog/runtime/message-module.md) |
| `runtime.message-registry` | Message and handler type registry | runtime | GA | Register and resolve message and handler types | `LiteBus.Messaging` | [message-registry.md](../catalog/runtime/message-registry.md) |
| `runtime.message-resolution` | Message resolve strategies | runtime | GA | Polymorphic and assignable-type handler lookup | `LiteBus.Messaging` | [message-resolution.md](../catalog/runtime/message-resolution.md) |
| `runtime.message-serialization` | Message serialization | runtime | GA | JSON serialization for envelopes and wire payloads | `LiteBus.Messaging` | [message-serialization.md](../catalog/runtime/message-serialization.md) |
| `runtime.module-configuration` | Module configuration and shared context | runtime | GA | Per-build context bag and manifest registration hooks | `LiteBus.Runtime` | [module-configuration.md](../catalog/runtime/module-configuration.md) |
| `runtime.module-dependencies` | Module dependency ordering | runtime | GA | `IRequires<T>` topological ordering | `LiteBus.Runtime` | [module-dependencies.md](../catalog/runtime/module-dependencies.md) |
| `runtime.module-registry` | Module registry and build order | runtime | GA | Register modules and compute build order | `LiteBus.Runtime` | [module-registry.md](../catalog/runtime/module-registry.md) |
| `runtime.modules` | Module contract | runtime | GA | `IModule` lifecycle for compose-time registration | `LiteBus.Runtime.Abstractions` | [modules.md](../catalog/runtime/modules.md) |
| `runtime.payload-protection` | Payload encryption at rest | runtime | GA | `IPayloadEncryptor` hook for stored message bodies | `LiteBus.Messaging` | [payload-protection.md](../catalog/runtime/payload-protection.md) |
| `runtime.trace-metadata` | Trace metadata and propagation | runtime | GA | W3C trace context and correlation on envelopes | `LiteBus.Messaging.Abstractions` | [trace-metadata.md](../catalog/runtime/trace-metadata.md) |

### Saga (16)

| ID | Name | Axis | Maturity | Summary | Packages | Deep doc |
| --- | --- | --- | --- | --- | --- | --- |
| `saga.correlation-and-tenancy` | Correlation and tenancy | saga | Extension | Scope saga state by correlation id and tenant | `LiteBus.Saga.Abstractions` | [correlation-and-tenancy.md](../catalog/saga/correlation-and-tenancy.md) |
| `saga.handler-context` | Handler saga context | saga | Extension | `ISagaContext` for load, mutate, and complete state | `LiteBus.Saga` | [handler-context.md](../catalog/saga/handler-context.md) |
| `saga.in-memory-store` | In-memory saga store | saga | Extension | Process-lifetime saga persistence for development and tests | `LiteBus.Saga` | [in-memory-store.md](../catalog/saga/in-memory-store.md) |
| `saga.inbox-command-scope` | Inbox command scope re-attach | saga | Extension | Re-attach saga scope in nested DI during inbox dispatch | `LiteBus.Saga.InboxIntegration` | [inbox-command-scope.md](../catalog/saga/inbox-command-scope.md) |
| `saga.inbox-integration` | Inbox saga integration | saga | Extension | `EnableSaga()` on inbox module builder | `LiteBus.Saga.InboxIntegration` | [inbox-integration.md](../catalog/saga/inbox-integration.md) |
| `saga.optimistic-concurrency` | Optimistic concurrency | saga | Extension | Version checks on concurrent saga saves | `LiteBus.Saga` | [optimistic-concurrency.md](../catalog/saga/optimistic-concurrency.md) |
| `saga.postgresql-storage` | PostgreSQL saga storage | saga | Extension | Durable `ISagaStore` on PostgreSQL | `LiteBus.Saga.Storage.PostgreSql` | [postgresql-storage.md](../catalog/saga/postgresql-storage.md) |
| `saga.entity-framework-core-storage` | Entity Framework Core saga storage | saga | Extension | Durable `ISagaStore` on Entity Framework Core | `LiteBus.Saga.Storage.EntityFrameworkCore` | [entity-framework-core-storage.md](../catalog/saga/entity-framework-core-storage.md) |
| `saga.marten-storage` | Marten saga storage | saga | Extension | Durable `ISagaStore` on Marten | `LiteBus.Saga.Storage.Marten` | [marten-storage.md](../catalog/saga/marten-storage.md) |
| `saga.sqlite-storage` | SQLite saga storage | saga | Extension | Durable `ISagaStore` on SQLite | `LiteBus.Saga.Storage.Sqlite` | [sqlite-storage.md](../catalog/saga/sqlite-storage.md) |
| `saga.processor-hook` | Saga processor hook | saga | Extension | Load and save saga state around inbox dispatch | `LiteBus.Saga` | [processor-hook.md](../catalog/saga/processor-hook.md) |
| `saga.state-registration` | Saga state type registration | saga | Extension | Map command contracts to saga state types | `LiteBus.Saga.InboxIntegration` | [state-registration.md](../catalog/saga/state-registration.md) |
| `saga.store` | Saga store contract | saga | Extension | `ISagaStore` persistence abstraction | `LiteBus.Saga.Abstractions` | [store.md](../catalog/saga/store.md) |
| `saga.orchestrator` | Saga orchestrator | saga | Extension | Run workflow steps with held wakeups and step outcomes mapped to saga status | `LiteBus.Saga`, `LiteBus.Saga.Abstractions` | [orchestrator.md](../catalog/saga/orchestrator.md) |
| `saga.outbox-integration` | Saga outbox integration | saga | Extension | Attach saga scope to outbox event dispatch instead of inbox command dispatch | `LiteBus.Saga.OutboxIntegration` | [outbox-integration.md](../catalog/saga/outbox-integration.md) |
| `saga.opentelemetry` | Saga OpenTelemetry | saga | Extension | Saga lifecycle counters and the stuck-instance diagnostic probe | `LiteBus.Saga.Extensions.OpenTelemetry` | [opentelemetry.md](../catalog/saga/opentelemetry.md) |

### Storage (38)

| ID | Name | Axis | Maturity | Summary | Packages | Deep doc |
| --- | --- | --- | --- | --- | --- | --- |
| `storage.auditing.adapter.efcore` | Auditing EF Core adapter | storage | GA | EF Core audit trail and chain store over application entities | `LiteBus.Auditing.Storage.EntityFrameworkCore` | [storage.auditing.adapter.efcore.md](../catalog/storage/storage.auditing.adapter.efcore.md) |
| `storage.auditing.adapter.marten` | Auditing Marten adapter | storage | GA | Marten audit trail and chain store over audit documents | `LiteBus.Auditing.Storage.Marten` | [storage.auditing.adapter.marten.md](../catalog/storage/storage.auditing.adapter.marten.md) |
| `storage.auditing.adapter.postgresql` | Auditing PostgreSQL adapter | storage | GA | Npgsql audit trail and chain store on the audit tables | `LiteBus.Auditing.Storage.PostgreSql` | [storage.auditing.adapter.postgresql.md](../catalog/storage/storage.auditing.adapter.postgresql.md) |
| `storage.auditing.adapter.sqlite` | Auditing SQLite adapter | storage | GA | SQLite audit trail and chain store on the audit tables | `LiteBus.Auditing.Storage.Sqlite` | [storage.auditing.adapter.sqlite.md](../catalog/storage/storage.auditing.adapter.sqlite.md) |
| `storage.commands.adapter.efcore` | Command EF Core adapter | storage | GA | EF Core command unit of work and idempotency store | `LiteBus.Commands.Storage.EntityFrameworkCore` | [storage.commands.adapter.efcore.md](../catalog/storage/storage.commands.adapter.efcore.md) |
| `storage.commands.adapter.marten` | Command Marten adapter | storage | GA | Unit of work, idempotency store, and audit trail over the Marten session | `LiteBus.Commands.Storage.Marten` | [Marten unit of work, idempotency, and audit](../integrations/commands-marten.md) |
| `storage.commands.adapter.sqlite` | Command SQLite idempotency adapter | storage | GA | File based idempotency-key store for commands on one host | `LiteBus.Commands.Storage.Sqlite` | [storage.commands.adapter.sqlite.md](../catalog/storage/storage.commands.adapter.sqlite.md) |
| `storage.commands.adapter.postgresql` | Command PostgreSQL idempotency adapter | storage | GA | Shared idempotency-key table for commands mediated on several hosts | `LiteBus.Commands.Storage.PostgreSql` | [PostgreSQL idempotency store](../integrations/commands-postgresql-idempotency-store.md) |
| `storage.commands.recurring.efcore` | Command recurring EF Core adapter | storage | GA | EF Core recurring single-flight lease and occurrence store | `LiteBus.Commands.Recurring.Storage.EntityFrameworkCore` | [storage.commands.recurring.efcore.md](../catalog/storage/storage.commands.recurring.efcore.md) |
| `storage.commands.recurring.postgresql` | Command recurring PostgreSQL adapter | storage | GA | PostgreSQL recurring single-flight lease and occurrence store | `LiteBus.Commands.Recurring.Storage.PostgreSql` | [storage.commands.recurring.postgresql.md](../catalog/storage/storage.commands.recurring.postgresql.md) |
| `storage.commands.recurring.sqlite` | Command recurring SQLite adapter | storage | GA | SQLite recurring single-flight lease and occurrence store | `LiteBus.Commands.Recurring.Storage.Sqlite` | [storage.commands.recurring.sqlite.md](../catalog/storage/storage.commands.recurring.sqlite.md) |
| `storage.composite.operations-store` | Operations composite store | storage | GA | Dead-letter, retention, diagnostics, query, purge roles | `LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*` | [storage.composite.operations-store.md](../catalog/storage/storage.composite.operations-store.md) |
| `storage.composite.processing-store` | Processing composite store | storage | GA | Lease and state-writer roles for processors | `LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*` | [storage.composite.processing-store.md](../catalog/storage/storage.composite.processing-store.md) |
| `storage.efcore.schema-ownership` | EF Core schema ownership | storage | GA | App-owned migrations, with LiteBus mapping helpers only | `LiteBus.Storage.EntityFrameworkCore` | [storage.efcore.schema-ownership.md](../catalog/storage/storage.efcore.schema-ownership.md) |
| `storage.efcore.shared-infra` | EF Core shared infrastructure | storage | GA | Provider-specific lease SQL and bulk updates | `LiteBus.Storage.EntityFrameworkCore` | [storage.efcore.shared-infra.md](../catalog/storage/storage.efcore.shared-infra.md) |
| `storage.efcore.sqlite-unit-of-work` | EF Core SQLite unit of work | storage | GA | EF Core commits EF Core and native SQLite writes in the same command unit of work | `LiteBus.Storage.EntityFrameworkCore.Sqlite` | [storage.efcore.sqlite-unit-of-work.md](../catalog/storage/storage.efcore.sqlite-unit-of-work.md) |
| `storage.inbox.adapter.efcore` | Inbox EF Core adapter | storage | GA | DbContext-backed inbox store with all roles | `LiteBus.Inbox.Storage.EntityFrameworkCore` | [storage.inbox.adapter.efcore.md](../catalog/storage/storage.inbox.adapter.efcore.md) |
| `storage.inbox.adapter.inmemory` | Inbox InMemory adapter | storage | GA | Thread-safe in-process inbox store for tests | `LiteBus.Inbox.Storage.InMemory` | [storage.inbox.adapter.inmemory.md](../catalog/storage/storage.inbox.adapter.inmemory.md) |
| `storage.inbox.adapter.sqlite` | Inbox SQLite adapter | storage | GA | File based inbox store with all roles on one host | `LiteBus.Inbox.Storage.Sqlite` | [storage.inbox.adapter.sqlite.md](../catalog/storage/storage.inbox.adapter.sqlite.md) |
| `storage.inbox.adapter.postgresql` | Inbox PostgreSQL adapter | storage | GA | Npgsql inbox store with all roles on one singleton | `LiteBus.Inbox.Storage.PostgreSql` | [storage.inbox.adapter.postgresql.md](../catalog/storage/storage.inbox.adapter.postgresql.md) |
| `storage.outbox.adapter.efcore` | Outbox EF Core adapter | storage | GA | DbContext-backed outbox store with all roles | `LiteBus.Outbox.Storage.EntityFrameworkCore` | [storage.outbox.adapter.efcore.md](../catalog/storage/storage.outbox.adapter.efcore.md) |
| `storage.outbox.adapter.inmemory` | Outbox InMemory adapter | storage | GA | Thread-safe in-process outbox store for tests | `LiteBus.Outbox.Storage.InMemory` | [storage.outbox.adapter.inmemory.md](../catalog/storage/storage.outbox.adapter.inmemory.md) |
| `storage.outbox.adapter.marten` | Outbox Marten adapter | storage | GA | Transactional outbox writes queued on the current Marten session | `LiteBus.Outbox.Storage.Marten` | [Outbox Marten storage](../integrations/outbox-marten-storage.md) |
| `storage.outbox.adapter.postgresql` | Outbox PostgreSQL adapter | storage | GA | Npgsql outbox store with all roles on one singleton | `LiteBus.Outbox.Storage.PostgreSql` | [storage.outbox.adapter.postgresql.md](../catalog/storage/storage.outbox.adapter.postgresql.md) |
| `storage.outbox.adapter.sqlite` | Outbox SQLite adapter | storage | GA | File based outbox store with all roles on one host | `LiteBus.Outbox.Storage.Sqlite` | [storage.outbox.adapter.sqlite.md](../catalog/storage/storage.outbox.adapter.sqlite.md) |
| `storage.postgresql.schema-management` | PostgreSQL schema management | storage | GA | DDL templates, ensure and validate, drift detection | `LiteBus.Storage.PostgreSql` | [storage.postgresql.schema-management.md](../catalog/storage/storage.postgresql.schema-management.md) |
| `storage.postgresql.shared-infra` | PostgreSQL shared infrastructure | storage | GA | Quoting, advisory locks, idempotency helpers | `LiteBus.Storage.PostgreSql` | [storage.postgresql.shared-infra.md](../catalog/storage/storage.postgresql.shared-infra.md) |
| `storage.postgresql.work-signal` | PostgreSQL work signal | storage | GA | NOTIFY-driven processor wake with poll fallback | `LiteBus.Storage.PostgreSql` | [storage.postgresql.work-signal.md](../catalog/storage/storage.postgresql.work-signal.md) |
| `storage.projections.adapter` | Projection storage adapters | storage | GA | EF Core and Marten projection processed-event stores | `LiteBus.Projections.Storage.EntityFrameworkCore`, `LiteBus.Projections.Storage.Marten` | [storage.projections.adapter.md](../catalog/storage/storage.projections.adapter.md) |
| `storage.role.append` | Append store role | storage | GA | Accept inbox commands and enqueue outbox events | `LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*` | [storage.role.append.md](../catalog/storage/storage.role.append.md) |
| `storage.role.dead-letter` | Dead-letter store role | storage | GA | Manual replay of dead-lettered rows | `LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*` | [storage.role.dead-letter.md](../catalog/storage/storage.role.dead-letter.md) |
| `storage.role.diagnostics` | Diagnostics store role | storage | GA | Status counts and schema version for operators | `LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*` | [storage.role.diagnostics.md](../catalog/storage/storage.role.diagnostics.md) |
| `storage.role.lease` | Lease store role | storage | GA | Atomic claim of due rows for processor passes | `LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*` | [storage.role.lease.md](../catalog/storage/storage.role.lease.md) |
| `storage.role.query-purge` | Query and purge store roles | storage | GA | Filtered message queries and destructive purge | `LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*` | [storage.role.query-purge.md](../catalog/storage/storage.role.query-purge.md) |
| `storage.role.retention` | Retention store role | storage | GA | Delete aged terminal rows by completion time | `LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*` | [storage.role.retention.md](../catalog/storage/storage.role.retention.md) |
| `storage.role.state-writer` | State writer store role | storage | GA | Persist completed, retry, and dead-letter outcomes | `LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*` | [storage.role.state-writer.md](../catalog/storage/storage.role.state-writer.md) |
| `storage.sqlite.shared-infra` | SQLite shared infrastructure | storage | GA | Shared SQLite connection, schema, transaction, and work-signal primitives | `LiteBus.Storage.Sqlite` | [storage.sqlite.shared-infra.md](../catalog/storage/storage.sqlite.shared-infra.md) |
| `storage.transactional.writes` | Transactional store bindings | storage | GA | Domain and messaging rows in one database transaction | `LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*` | [storage.transactional.writes.md](../catalog/storage/storage.transactional.writes.md) |

### Transport (15)

| ID | Name | Axis | Maturity | Summary | Packages | Deep doc |
| --- | --- | --- | --- | --- | --- | --- |
| `transport.amqp-adapter` | AMQP (RabbitMQ) adapter | transport | GA | RabbitMQ publish and consume with manual acknowledgement | `LiteBus.Transport.Amqp` | [amqp.md](../catalog/transport/amqp.md) |
| `transport.aws-sqs-adapter` | AWS SQS adapter | transport | Beta | SQS publish and long-poll consume | `LiteBus.Transport.AwsSqs` | [aws-sqs.md](../catalog/transport/aws-sqs.md) |
| `transport.azure-service-bus-adapter` | Azure Service Bus adapter | transport | Beta | Service Bus publish and peek-lock consume | `LiteBus.Transport.AzureServiceBus` | [azure-service-bus.md](../catalog/transport/azure-service-bus.md) |
| `transport.canonical-headers` | Canonical wire headers | transport | GA | Stable header names for contract, idempotency, trace | `LiteBus.Transport.Abstractions` | [canonical-headers.md](../catalog/transport/canonical-headers.md) |
| `transport.circuit-breaker` | Transport circuit breaker | transport | GA | Fail-fast publish when broker is unhealthy | `LiteBus.Transport` | [circuit-breaker.md](../catalog/transport/circuit-breaker.md) |
| `transport.consumer-handler-invoker` | Consumer handler invoker | transport | GA | Deserialize and invoke handlers without inbox ingress | `LiteBus.Transport` | [consumer-handler-invoker.md](../catalog/transport/consumer-handler-invoker.md) |
| `transport.envelope-header-mapping` | Envelope-to-header mapping | transport | GA | Map durable metadata to wire headers on publish | `LiteBus.Transport` | [envelope-header-mapping.md](../catalog/transport/envelope-header-mapping.md) |
| `transport.inmemory-adapter` | In-memory adapter | transport | GA | Channel-based in-process broker for tests | `LiteBus.Transport.InMemory` | [inmemory.md](../catalog/transport/inmemory.md) |
| `transport.kafka-adapter` | Kafka adapter | transport | GA | Kafka produce and consume via Confluent client | `LiteBus.Transport.Kafka` | [kafka.md](../catalog/transport/kafka.md) |
| `transport.manual-acknowledgement` | Manual acknowledgement model | transport | GA | Explicit accept, requeue, and discard on consume | `LiteBus.Transport.Abstractions` | [manual-acknowledgement.md](../catalog/transport/manual-acknowledgement.md) |
| `transport.metrics` | Circuit breaker metrics | transport | GA | OpenTelemetry gauges for breaker state | `LiteBus.Transport` | [metrics.md](../catalog/transport/metrics.md) |
| `transport.publish-consume-contracts` | Publish and consume contracts | transport | GA | `ITransportPublisher` and `IMessageConsumer` surface | `LiteBus.Transport.Abstractions` | [publish-consume-contracts.md](../catalog/transport/publish-consume-contracts.md) |
| `transport.single-broker-registration` | Single broker per process | transport | GA | One transport module allowed per host | `LiteBus.Transport` | [single-broker-registration.md](../catalog/transport/single-broker-registration.md) |
| `transport.tenant-routing` | Tenant routing strategy | transport | GA | Route publish and consume paths by tenant metadata | `LiteBus.Transport` | [tenant-routing.md](../catalog/transport/tenant-routing.md) |
| `transport.tracing` | Publish and consume tracing | transport | GA | Distributed trace propagation on the wire | `LiteBus.Transport` | [tracing.md](../catalog/transport/tracing.md) |

---

## Axis Index

### [Analyzers](../catalog/analyzers/README.md) (29 capabilities)

This axis ships compile-time Roslyn rules (LB1001 through LB1031; LB1002 and LB1006 are reserved and never shipped) that guard handler registration, durable contracts, inbox accept semantics, EF transactional wiring, processor and dispatcher coupling, audit and required declarations, shortcut contracts, handler priority, command handler discipline, and domain-event outbox decisions. It has no runtime dependency on LiteBus libraries.

Application projects reference `LiteBus.Analyzers`, and the protected axes (mediator, durable core, dispatch, storage) must be part of the composition for the rules to apply.

### [Dispatch](../catalog/dispatch/README.md) (16 capabilities)

Dispatch turns leased durable envelopes into side effects through in-process mediators or broker transports. Each inbox or outbox module registers exactly one dispatcher.

Dispatch requires `durable-core.inbox-processor` or `durable-core.outbox-processor`, a matching storage adapter, and, for broker paths, `transport.*` plus ingress on consuming services.

### [Durable Core](../catalog/durable-core/README.md) (26 capabilities)

This axis covers accept and enqueue, processors, lease, retry, and dead-letter handling, idempotency, transactional writes, operations, per-handler delivery, immediate dispatch, domain event staging, ambient trace, read-model projections and their storage adapters, and the semantic guarantees behind reliable messaging.

It requires `runtime.contract-registry`, `runtime.message-serialization`, a storage adapter (via `storage.*`), a dispatch adapter (via `dispatch.*`), and, for broker intake, optional `ingress.*`.

### [Hosting](../catalog/hosting/README.md) (16 capabilities)

This axis covers `AddLiteBus`, the module registry, the manifest model, generic host orchestration, ASP.NET health and management, the ASP.NET Core Idempotency-Key filter, and the OpenTelemetry registration bridges.

It requires `runtime.modules` and `runtime.litebus-builder`, and it consumes manifest entries registered by durable, ingress, and storage modules.

### [Ingress](../catalog/ingress/README.md) (14 capabilities)

Ingress moves broker deliveries into inbox accept. It handles commands only, and it pairs transport consumption with inbox storage.

It requires `LiteBus.Inbox.Ingress`, a matching `LiteBus.Transport.*`, inbox storage, and `durable-core.inbox-acceptance`.

### [Mediator](../catalog/mediator/README.md) (26 capabilities)

This axis covers in-process commands, queries, and events. They share one pipeline with priority, filtering, registration, idempotency, authorization, auditing, unit of work, command batches, recurring commands and batches, inbound parsing, holds, and the mediation test harness.

It requires `runtime.message-module`, `runtime.message-mediator`, and the semantic packages (`LiteBus.Commands`, `LiteBus.Queries`, `LiteBus.Events`).

### [Runtime](../catalog/runtime/README.md) (18 capabilities)

This axis covers the module graph, message registry, contract registry, core mediator engine, serialization, and trace metadata. It is the foundation for all other axes.

It requires nothing beyond platform contracts, and hosting bridges consume its output.

### [Saga](../catalog/saga/README.md) (16 capabilities)

Saga keeps Extension-tier correlated state for inbox command dispatch and outbox event dispatch, with an orchestrator for step workflows, storage adapters for PostgreSQL, SQLite, Entity Framework Core, and Marten, and OpenTelemetry counters with a stuck-instance probe. It is not a full workflow engine.

It requires `durable-core.inbox-processor`, `durable-core.processor-hooks`, and inbox in-process or remote dispatch with a shared store for multi-step workflows.

### [Storage](../catalog/storage/README.md) (38 capabilities)

This axis covers store roles, the PostgreSQL, SQLite, EF, InMemory, and Marten adapters for inbox, outbox, auditing, commands, recurring leases, and projections, command idempotency stores, the EF Core SQLite unit of work, schema management, transactional bindings, and work signals.

It requires `durable-core.durable-storage`, and its adapters register inside `AddInbox` and `AddOutbox` builders.

### [Transport](../catalog/transport/README.md) (15 capabilities)

Transport is the broker-neutral publish and consume platform. Each process uses one broker adapter.

It requires `runtime.message-serialization` and `runtime.contract-registry` for wire contract headers, and `dispatch.*` and `ingress.*` consume it.

---

## Capability Page Template

Each standalone file under `docs/catalog/<axis>/` follows this layout. Axis folders contain only capability pages and `README.md` (no axis-level test or scenario files).

| Section | Purpose |
| --- | --- |
| **Header** | ID, name, maturity, summary |
| **What it does** | Behavior and boundaries in prose |
| **Public surface** | How consumers use the capability (see the subsections below) |
| **Packages** | Installable NuGet IDs |
| **Requires** | Other capability IDs |
| **Invariants** | Rules that must always hold |
| **Non-goals** | Technical limits of the implementation |
| **Observability** | Telemetry, logs, health signals (see below) |
| **References** | Links to narrative guides |
| **Test coverage** | Proof and gaps (see below) |

### Public Surface Subsections

Use only subsections that apply:

| Subsection | Documents |
| --- | --- |
| **Consumer contracts** | Interfaces and types the application implements or registers |
| **Invocation** | Runtime entry points (`SendAsync`, `AcceptAsync`, store methods), with their parameters, returns, and typical call site |
| **Registration** | Module builders, `Use*` extensions, dependency injection wiring at compose time |
| **Configuration** | Options and settings, marked as compose-time or per-call |
| **Extension points** | Hooks, pipeline stages, open generics, strategies |

### Observability

When instruments exist, document each one with:

- **name** (the public constant when one is shipped);
- **kind** (counter, gauge, histogram, Activity, log EventId);
- **when emitted**;
- **tags**;
- **how to enable** (the package or `AddOpenTelemetry` extension);
- **operational note** (what to alert on).

When none exist, state that explicitly and name practical alternatives (application logging, cross-axis meters, analyzers).

### Test Coverage Model

Each capability file ends with **Test coverage**:

| Subsection | Purpose |
| --- | --- |
| **Covered use cases** | One `#### \`ClassName.MethodName\`` block per test method |
| **Untested use cases** | Supported behavior without automated proof (table with priority) |
| **Out-of-scope use cases** | Deliberate product limits, not missing tests |

Write one covered use case block per test method:

```markdown
#### `ClassName.MethodName`

- **Use case**: plain-English situation (DDD term)
- **Test kind**: Unit | Integration | Component | Analyzer | Manual/CI-only
- **Description**: fixture and setup
- **Behavior**: action under test
- **Expected outcome**: assertion target
- **Remarks**: project path, inherited contract suite, CI fixture notes
```

### Test Kind Vocabulary

| Kind | Typical LiteBus usage |
| --- | --- |
| **Unit** | InMemory stores, single-class mediator or registry tests |
| **Integration** | PostgreSQL fixtures, broker emulators, end-to-end processor paths |
| **Component** | Multi-module hosts (`*ComponentHost`, composition smoke tests) |
| **Analyzer** | Roslyn driver tests in `LiteBus.Analyzers.Tests` |
| **Manual/CI-only** | Documented runs outside default CI (live cloud soak) |

### Axis Test Coverage Pointers

| Axis | README | Notable test projects |
| --- | --- | --- |
| Mediator | [catalog/mediator/README.md](../catalog/mediator/README.md) | `CommandModule`, `QueryModule`, `EventModule`, `MessageModule` unit tests |
| Durable core | [catalog/durable-core/README.md](../catalog/durable-core/README.md) | `LiteBus.Inbox*`, `LiteBus.Outbox*` unit and integration tests |
| Storage | [catalog/storage/README.md](../catalog/storage/README.md) | `LiteBus.Storage.*`, `*.Storage.*` unit and PostgreSQL integration tests |
| Dispatch | [catalog/dispatch/README.md](../catalog/dispatch/README.md) | `LiteBus.Durable.IntegrationTests`, `LiteBus.Runtime.UnitTests` |
| Ingress | [catalog/ingress/README.md](../catalog/ingress/README.md) | `LiteBus.Durable.IntegrationTests` (`Ingress/`) |
| Transport | [catalog/transport/README.md](../catalog/transport/README.md) | `LiteBus.Transport.*`, `LiteBus.Transport.Testing`, `LiteBus.Transport.IntegrationTesting` |
| Hosting | [catalog/hosting/README.md](../catalog/hosting/README.md) | `Runtime`, `Extensions`, OpenTelemetry integration tests |
| Saga | [catalog/saga/README.md](../catalog/saga/README.md) | `LiteBus.Saga.UnitTests`, `LiteBus.Saga.Storage.PostgreSql.UnitTests`, `LiteBus.Storage.IntegrationTests`, `LiteBus.Runtime.UnitTests` |
| Runtime | [catalog/runtime/README.md](../catalog/runtime/README.md) | `LiteBus.Runtime*`, `Messaging` unit tests |
| Analyzers | [catalog/analyzers/README.md](../catalog/analyzers/README.md) | `LiteBus.Analyzers.UnitTests` (LB1001-LB1031) |

---

## Cross-Axis Gaps

This table synthesizes the per-capability **Untested use cases** and **Out-of-scope use cases** sections. "Expansion candidate" indicates whether a LiteBus capability is a natural fit (Yes), partial or roadmap (Partial), or an intentional non-goal (No).

| Priority | Gap | Affected axes | Current Alternative | Expansion candidate? |
| --- | --- | --- | --- | --- |
| 1 | HTTP and webhook ingress and outbox dispatch | ingress, durable-core, dispatch, transport | Controllers call `IInbox.AcceptAsync`, with a custom `IOutboxDispatcher` for HTTP callbacks | Yes ([Roadmap](../roadmap/README.md)) |
| 2 | Exactly-once end-to-end delivery | durable-core, dispatch, transport, ingress, mediator | At-least-once delivery with accept deduplication, plus in-process idempotency claims for commands | Partial (claims cover commands only) |
| 3 | Dedicated SQL Server or non-relational durable storage | storage, durable-core | EF Core adapter with a SQL Server provider, or a custom store implementation | Yes (SQL Server adapter on roadmap) |
| 4 | Beta broker production maturity (Kafka, SQS, Azure) | transport, ingress, dispatch, durable-core | Emulator and LocalStack CI, with soak testing before critical loads | Partial (tier promotion) |
| 5 | Inbox in-process event replay | dispatch, durable-core, mediator | Route through command handlers or the outbox event path | Yes (roadmap extension) |
| 6 | Transactional inbox and saga single commit | saga, durable-core, storage | Separate connections, with idempotent handler design | Yes (future store seam) |
| 7 | Multi-broker fan-out in one host | transport, dispatch | Multiple hosts or custom dispatcher | No (granular opt-in by design) |
| 8 | Distributed or network mediator | mediator, transport | The API edge invokes the local mediator, and the durable axes cover cross-service messaging | No (by design) |
| 9 | Compile-time guards for storage and ingress pairing | analyzers, dispatch, ingress | Manual review, backed by runtime compose exceptions | Yes (LB-style rules) |
| 10 | Contract version migration and schema registry | durable-core, runtime, analyzers | Dual registration, then drain the old version | Partial (CLI on roadmap) |
| 11 | Built-in Grafana and dashboard bundles | hosting, transport, ingress | Documented metric names with app-owned dashboards | Partial (documentation and recipes) |
| 12 | Saga outbox integration and remote scope propagation | saga, dispatch | Inbox-only hooks, and the consumer host enables saga with a shared store | Partial |
| 13 | Deep storage deduplication (`RelationalMessageStore`) | storage | Separate inbox and outbox relational store orchestration | Yes ([Roadmap-Deep-Storage-Dedup](../roadmap/storage-deduplication.md)) |
| 14 | Flat convenience registration (`UsePostgreSqlInbox`) | hosting, durable-core, dispatch | Nested `AddInbox` builders | Partial (deferred ergonomics) |

In-process mediation OpenTelemetry is available, so it is not a gap. `MessageModuleBuilder.UseTelemetry` configures one span per mediation, with duration, outcome, and decision instruments on the `LiteBus.Mediation` source and meter, plus opt-in per-stage spans and metrics. The `LiteBus.Messaging.Extensions.OpenTelemetry` package exports them. See [Mediation Telemetry](../concepts/handler-pipeline.md#mediation-telemetry).

---

## Expansion Guide

To add a new LiteBus capability:

1. Choose the axis. Match dependency role rules in [Dependency graph](../architecture/dependency-graph.md). New broker glue belongs in transport plus dispatch, ingress, or both, not in durable core.

2. Add catalog files under `site/content/docs/catalog/<axis>/`.
   - Write one standalone capability markdown file using the [capability page template](#capability-page-template), with `axis.slug`, maturity, summary, **Public surface**, packages, requires, invariants, non-goals, **Observability**, and **Test coverage** with one block per covered test method.
   - Update the axis `README.md` capability table only.
   - Add or extend tests, with one covered use case block per new test method.

3. Update this root catalog. Add a row to the master capability table, adjust axis counts, and revisit cross-axis gaps if the new capability closes a documented gap.

4. Update sibling docs when shipping code:
   - [Architecture.md](../architecture/README.md) for invariants and feature sections
   - [Dependency-Graph.md](../architecture/dependency-graph.md) for new packages and dependency-role placement
   - [Roadmap.md](../roadmap/README.md) when planned scope changes or becomes part of the current product
   - Feature guides (`Inbox.md`, transport guides, and similar) for narrative registration recipes
   - [Analyzers.md](analyzers.md) and `LiteBus.Analyzers` tests if compile-time rules apply
   - [Feature Index](feature-index.md) when the capability belongs in the quick package map

5. Preserve granular packaging. Do not merge orthogonal adapters into kitchen-sink packages unless an explicit breaking packaging change is approved.

---

## Related Documentation

- [Architecture](../architecture/README.md)
- [Dependency graph](../architecture/dependency-graph.md)
- [Extending](../extending/README.md)
- [Roadmap](../roadmap/README.md)
- [Glossary](glossary.md)
- Per-axis catalogs: [analyzers](../catalog/analyzers/README.md), [dispatch](../catalog/dispatch/README.md), [durable-core](../catalog/durable-core/README.md), [hosting](../catalog/hosting/README.md), [ingress](../catalog/ingress/README.md), [mediator](../catalog/mediator/README.md), [runtime](../catalog/runtime/README.md), [saga](../catalog/saga/README.md), [storage](../catalog/storage/README.md), [transport](../catalog/transport/README.md)
