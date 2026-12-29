# Architecture Overview

LiteBus mediates messages in process and stores durable work through separate storage, dispatch, and ingress adapters. Broker SDKs stay outside the mediator packages, and each package you reference maps to one dependency role in the table below.

Prerequisites: [Getting Started](../getting-started/README.md) for a first composition, and [Package and Feature Index](packages.md) for the package behind each adapter named here.

## Why and When to Use

You use this page when you compose a new LiteBus application and must decide which packages to reference, or when a composition error names a module, a role boundary, or a missing dispatcher. The role matrix tells you which references a package may carry, the composition graph tells you where storage, dispatch, and ingress attach, and the manifest section tells you what runs at host startup. You do not use this page in place of the feature pages: pipeline behavior lives in [The Handler Pipeline](../mediation/pipeline.md), and durable accept and enqueue contracts live in [Durable Messaging](../durable-messaging/README.md).

For an Orders service, you register commands and inbox storage on the inbox parent builder, one AMQP dispatch adapter under that builder, and the AMQP transport module at the root. You reference no Kafka, Marten, or saga packages for that composition.

## Dependency Roles and Package Boundaries

Every package belongs to exactly one dependency role, and a package may reference only the roles the matrix allows. The living inventory with the exact allowlist per package is the [Dependency Graph](https://github.com/litenova/LiteBus/blob/main/docs/maintainers/dependency-graph.md) in the repository.

| Role | Responsibility | Main packages |
| --- | --- | --- |
| Platform contracts | Container-neutral modules, dispatch scope, and transport contracts | `LiteBus.Runtime.Abstractions`, `LiteBus.Transport.Abstractions` |
| Mediation contracts | Message and semantic handler contracts | `LiteBus.Messaging.Abstractions`, command, query, and event abstractions |
| Durable contracts | Durable metadata, leases, processor hooks, and axis contracts | `LiteBus.DurableMessaging.Abstractions`, `LiteBus.Inbox.Abstractions`, `LiteBus.Outbox.Abstractions`, `LiteBus.Saga.Abstractions`, `LiteBus.Projections.Abstractions` |
| Core implementations | Module runtime, mediation, semantic mediators, and durable processors | `LiteBus.Runtime`, `LiteBus.Messaging`, `LiteBus.Commands`, `LiteBus.Queries`, `LiteBus.Events`, `LiteBus.Inbox`, `LiteBus.Outbox`, `LiteBus.Saga`, `LiteBus.Auditing`, `LiteBus.Projections`, `LiteBus.Transport` |
| Technology adapters | Broker and persistence SDK ownership | `LiteBus.Transport.*`, `LiteBus.Storage.PostgreSql`, `LiteBus.Storage.EntityFrameworkCore`, `LiteBus.Storage.Sqlite`, `LiteBus.Auditing.Anchors.*` |
| Feature bridges | Storage, dispatch, ingress, and cross-feature integration | `LiteBus.Inbox.*`, `LiteBus.Outbox.*`, `LiteBus.Saga.InboxIntegration`, `LiteBus.Saga.OutboxIntegration`, `LiteBus.Commands.Recurring` |
| Host adapters | DI, hosting, telemetry, health, and ASP.NET Core mapping | `LiteBus.Runtime.Extensions.*`, `LiteBus.*.Extensions.*`, `LiteBus.Extensions.*` |
| Consumer tooling | Analyzer and application test support | `LiteBus.Analyzers`, `LiteBus.Testing.*`, `LiteBus.Storage.Testing`, `LiteBus.Transport.Testing` |

Vertical domain packages (durable messaging, saga, semantic mediators) do not reference each other or broker and ORM SDKs unless the dependency graph allows the edge. Horizontal platform packages (runtime, transport) do not reference vertical domain abstractions. Mapping between axes lives in feature bridges, because LiteBus.Messaging holds no audit, saga, or broker type.

## Module Composition Graph

Call the single `AddLiteBus(Action<ILiteBusBuilder>)` entry point and configure package extensions on `ILiteBusBuilder`. The builder exposes only `Modules`. Normal application code uses package-owned extensions such as `AddMessaging`, `AddCommands`, `AddInbox`, and `AddOutbox`. Each module contributes dependency descriptors, and the selected container adapter translates those descriptors into registrations.

```text
AddLiteBus(builder)
  -> AddMessaging, AddCommands, AddInbox(parent), AddOutbox(parent), ...
       -> child modules declared by the parent: storage, dispatch, ingress
       -> root transport module where a broker adapter requires one
  -> IModuleRegistry.BuildOrder() (topological order, then frozen)
  -> container adapter registers the descriptors
  -> LiteBusHostManifest for the generic host bridge
```

Composite modules implement `ICompositeModule`. `DeclareChildren` runs during `Register()` before any `Build()`, and the builder action runs inside `DeclareChildren`. Required ordering is expressed through `IRequires<TModule>` and composite ownership, not through registration markers scanned during `Build()`. The registry inserts children depth-first, validates the complete graph, and then sorts it before building any module. Registering the same module type twice throws `LiteBusConfigurationException` at compose time, and the `Add*` extensions configure the already registered module instead, so several application modules can add to one composition.

Compose through parent module builders. Register storage, dispatch, and ingress inside `AddInbox` or `AddOutbox` with `Use*` extensions, and register the transport module once at the root. A builder that declares children defers its registrations until its parent `Build()`, applies contracts before handler registrations, and applies queued registrations after every source of registrations has run. Core inbox and outbox modules register writers and processors only. When a processor is enabled without exactly one dispatcher, module `Build` throws `DurableStorageConfigurationException` during `AddLiteBus`, before any host startup task runs. See [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md).

## Mediation Pipeline

Commands, queries, and events travel through the messaging layer, and each kind enforces its own handler rule.

| Message kind | Entry point | Handler rule |
| --- | --- | --- |
| Command without result | `ICommandMediator.SendAsync(ICommand)` | exactly one main handler |
| Command with result | `ICommandMediator.SendAsync(ICommand<TResult>)` | exactly one main handler |
| Query | `IQueryMediator.QueryAsync` | exactly one main handler |
| Stream query | `IQueryMediator.StreamAsync` | exactly one stream handler |
| Event | `IEventMediator.PublishAsync` | zero or more handlers |

Pre-handlers, post-handlers, and error handlers run around the main handler. You order event handlers by priority, and they run sequentially or concurrently. The stage model, decision types, and vocabulary rules behind the pipeline are defined in [Decisions and Refusals](../mediation/decisions-and-refusals.md) and [Glossary](glossary.md).

## Handler Resolution and Lazy Scopes

The message registry turns registered CLR types into the handler lists a strategy runs. It keeps a message-centric view (one `MessageDescriptor` per message type, holding its handler descriptors) and a handler-centric view (`Handlers`, every descriptor in registration order, which modules read incrementally through `Count`). Both views are built during registration, not at mediation time.

A handler whose message type equals the message type is direct. A handler whose message type is a base type or interface the message derives from is indirect, which is the mechanism behind global and polymorphic handlers. An open generic handler such as `LoggingPreHandler<T>` is stored as a definition and closed over each concrete message type at registration, by building type arguments and letting the CLR enforce generic constraints. A command or query resolves exactly one main handler in this order: a direct handler, a handler for the message's own generic definition, then the indirect handler for the most-derived supertype. Two handlers for the same type throw `MultipleHandlerFoundException`, and a tie between equally derived indirect handlers throws `AmbiguousMessageResolveException`. Events run every direct and indirect main handler.

A message whose own type was never registered still resolves through a covering registered type (a base class, an interface, or its generic definition). On first dispatch, `MessageMediator` registers the runtime type, links the covering handlers, and closes open generic handlers over it. Handler lists publish copy-on-write, so a mediation reading a descriptor on another thread enumerates one consistent snapshot, and each module registers open generic handler definitions with the container so closures created after the container was built still resolve. Exact-type lookup uses `IMessageReader.Find`; assignability fallback enumerates committed descriptors. See [Routing, Filtering, and Generic Handlers](../mediation/routing-and-dispatch.md).

Scopes are lazy and per mediation. Microsoft DI and Autofac each provide one `IMessageDispatchScopeFactory`, and `MessageMediator` creates one dispatch scope per mediation and resolves every handler from it. The dispatch scope is a sibling of the ambient HTTP request scope, so a scoped `DbContext` in your handler is not the request `DbContext`, and two `SendAsync` calls inside one HTTP request get different scoped instances. Register handlers with scoped lifetime, which is the default from `RegisterFromAssembly`, and do not inject scoped services into singleton processor services. For per-mediation state, take `IExecutionContext` and use its `Data` store, which follows the message rather than the surrounding scope. When no dispatch-scope adapter is registered, messaging composition throws; a manual host that accepts root-provider dispatch selects `RootMessageDispatchScopeFactory` explicitly. See [Execution Context and Identity](../mediation/execution-context.md).

## Host Manifest

Modules register host work through `IModuleConfiguration`, and `AddLiteBus` exposes the result as `LiteBusHostManifest`. A single generic-host orchestrator runs the manifest entries: startup tasks run sequentially during `StartAsync`, background loops start only after every startup task succeeds, and a startup failure aborts host startup with background services unstarted. Core and adapter packages never register host framework types directly.

| Surface | Responsibility |
| --- | --- |
| `IStartupTask` | One-shot startup work through `RunAsync`, registered by `RegisterStartupTask` |
| `IBackgroundService` | Long-running loop through `ExecuteAsync`, registered by `RegisterBackgroundService` |
| `IDiagnosticCheck` | Framework-neutral readiness probe, registered by `RegisterDiagnosticCheck` |
| `LiteBusHostManifest` | Resolved manifest after module build, listing every entry by type |

Processors open a fresh dispatch scope for every leased envelope through `IMessageDispatchScopeFactory`. Schema initializers register as `IStartupTask` entries when schema creation on startup is enabled, and recurring command loops, inbox and outbox processors, cleanup services, and audit link and checkpoint services register as `IBackgroundService` entries. When you run without the generic host, you resolve a manifest entry and call `RunAsync` or `ExecuteAsync` yourself. See [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) and [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md).

## Storage and Dispatch Axes

A storage adapter implements small store interfaces against one logical table or DbSet. PostgreSQL, EF Core, SQLite, and InMemory implementations register one singleton instance for all roles on that store. The Marten outbox store is a PostgreSQL-backed facade over the PostgreSQL outbox implementation.

```text
Accept path
  IInbox.AcceptAsync(InboxAcceptItem) / IOutbox.EnqueueAsync(OutboxEnqueueItem)
    -> IInboxStore / IOutboxStore (commits immediately, or joins the caller transaction)
Process path
  processor -> lease store (LeasePendingAsync) -> dispatcher -> state writer
    (completed, retry, or dead-letter, fenced by lease owner and generation)
Operations path
  dead-letter store (replay), retention store (delete aged rows), diagnostics store
```

| Capability | Inbox roles | Outbox roles |
| --- | --- | --- |
| Append accepted work | `IInboxStore` | `IOutboxStore` |
| Lease due work | `IInboxLeaseStore` | `IOutboxLeaseStore` |
| Persist processor outcomes | `IInboxStateWriter` | `IOutboxStateWriter` |
| Requeue dead-lettered rows | `IInboxDeadLetterStore` | `IOutboxDeadLetterStore` |
| Delete aged terminal rows | `IInboxRetentionStore` | `IOutboxRetentionStore` |
| Queue diagnostics | `IInboxDiagnosticsStore` | `IOutboxDiagnosticsStore` |
| Query and purge rows | `IInboxMessageQuery`, `IInboxPurgeStore` | `IOutboxMessageQuery`, `IOutboxPurgeStore` |

Each pass leases a batch and fans envelopes to `DispatcherConcurrency` workers, renews leases on a heartbeat interval, and persists terminal outcomes per envelope. Each acquisition increments `lease_generation`, and renewal and terminal persistence require the current owner and generation, so an earlier attempt cannot complete after expiry and reacquisition. Register exactly one dispatcher per durable path: the in-process dispatchers replay through `ICommandMediator` and `IEventMediator`, and the broker dispatchers publish through `ITransportPublisher` from the shared `LiteBus.Inbox.Dispatch` and `LiteBus.Outbox.Dispatch` logic. See [Durable Inbox](../durable-messaging/inbox.md), [Transactional Outbox](../durable-messaging/outbox.md), and [Broker Transports](../integrations/transports/README.md).

## Diagnostics and Telemetry

### OpenTelemetry Metric Catalog

Instrument names are stable public constants on `LiteBusMediationTelemetry`, `LiteBusInboxTelemetry`, `LiteBusOutboxTelemetry`, `LiteBusInboxIngressTelemetry`, `LiteBusTransportTelemetry`, `LiteBusAuditingTelemetry`, and `LiteBusSagaTelemetry`. Register meters with `AddLiteBusMediationMetrics()`, `AddLiteBusInboxMetrics()`, `AddLiteBusOutboxMetrics()`, `AddLiteBusTransportMetrics()`, `AddLiteBusAuditingMetrics()`, and `AddLiteBusSagaMetrics()` from the matching `*.Extensions.OpenTelemetry` packages.

Ingress counters use the same `LiteBus.Inbox` meter as inbox processor metrics, so `AddLiteBusInboxMetrics()` exports both. LiteBus records transport circuit breaker gauges on the shared `LiteBus.Transport` meter, with the `litebus.transport.broker` dimension identifying the active adapter (`amqp`, `kafka`, `sqs`, `azure_service_bus`, `inmemory`). `AddLiteBusAmqpMetrics()` registers the same shared meter for backward compatibility.

| Meter | Instrument | Public constant | Description |
| --- | --- | --- | --- |
| `LiteBus.Mediation` | `litebus.mediation.duration` | `LiteBusMediationTelemetry.DurationInstrumentName` | Histogram in milliseconds with tags `litebus.message` and `litebus.outcome` |
| `LiteBus.Mediation` | `litebus.mediation.count` | `LiteBusMediationTelemetry.CountInstrumentName` | One per completed mediation with tags `litebus.message` and `litebus.outcome`, plus `litebus.code` when a decision stopped the mediation |
| `LiteBus.Mediation` | `litebus.mediation.stage.duration` | `LiteBusMediationTelemetry.StageDurationInstrumentName` | Histogram in milliseconds per pre stage, opt-in through `MediationTelemetryOptions.StageMetrics` |
| `LiteBus.Mediation` | `litebus.mediation.decisions` | `LiteBusMediationTelemetry.DecisionsInstrumentName` | One per mediation a stage stopped, with tags `litebus.message`, `litebus.stage`, `litebus.outcome`, `litebus.decided_by` |
| `LiteBus.Mediation` | `litebus.mediation.batch.duration` | `LiteBusMediationTelemetry.BatchDurationInstrumentName` | Histogram in seconds per command batch, tagged with `litebus.batch.outcome` (`committed` or `rolled_back`) |
| `LiteBus.Mediation` | `litebus.mediation.batch.size` | `LiteBusMediationTelemetry.BatchSizeInstrumentName` | Histogram of the number of commands in one command batch |
| `LiteBus.Inbox` | `litebus.inbox.queue.depth` | `LiteBusInboxTelemetry.QueueDepthInstrumentName` | Observable gauge with tag `litebus.inbox.status` |
| `LiteBus.Inbox` | `litebus.inbox.processor.state` | `LiteBusInboxTelemetry.ProcessorStateInstrumentName` | `0` Running, `1` Paused, `2` Draining |
| `LiteBus.Inbox` | `litebus.inbox.processor.persist_skipped` | `LiteBusInboxTelemetry.ProcessorPersistSkippedInstrumentName` | Skipped terminal persist when lease owner no longer matches |
| `LiteBus.Inbox` | `litebus.inbox.processor.persist_failed` | `LiteBusInboxTelemetry.ProcessorPersistFailedInstrumentName` | Terminal persist threw after successful handler dispatch |
| `LiteBus.Inbox` | `litebus.inbox.diagnostics.unavailable` | `LiteBusInboxTelemetry.DiagnosticsUnavailableInstrumentName` | Queue depth probe failed against the backing store |
| `LiteBus.Inbox` | `litebus.inbox.processor.lease_lost` | `LiteBusInboxTelemetry.ProcessorLeaseLostInstrumentName` | Incremented when inbox lease renewal fails during dispatch |
| `LiteBus.Inbox` | `litebus.inbox.cleanup.errors` | `LiteBusInboxTelemetry.CleanupErrorInstrumentName` | Incremented when inbox retention cleanup fails |
| `LiteBus.Inbox` | `litebus.inbox.processor.dispatch_duration` | `LiteBusInboxTelemetry.ProcessorDispatchDurationInstrumentName` | Histogram in milliseconds per envelope dispatch |
| `LiteBus.Inbox` | `litebus.inbox.processor.leases_acquired` | `LiteBusInboxTelemetry.ProcessorLeasesAcquiredInstrumentName` | Sum of inbox envelopes leased at the start of a pass |
| `LiteBus.Inbox` | `litebus.inbox.processor.persist_rejected` | `LiteBusInboxTelemetry.ProcessorPersistRejectedInstrumentName` | Terminal persist rejected an update because the lease was lost |
| `LiteBus.Inbox` | `ingress.ack_failed_after_accept` | `LiteBusInboxIngressTelemetry.AckFailedAfterAcceptInstrumentName` | Broker acknowledgement failed after a successful inbox accept |
| `LiteBus.Outbox` | `litebus.outbox.processor.persist_skipped` | `LiteBusOutboxTelemetry.ProcessorPersistSkippedInstrumentName` | Skipped terminal persist when lease owner no longer matches |
| `LiteBus.Outbox` | `litebus.outbox.processor.persist_failed` | `LiteBusOutboxTelemetry.ProcessorPersistFailedInstrumentName` | Terminal persist threw after successful broker publish |
| `LiteBus.Outbox` | `litebus.outbox.immediate_dispatch.count` | `LiteBusOutboxTelemetry.ImmediateDispatchCountInstrumentName` | One per envelope handled by immediate dispatch after a commit, tagged with `litebus.outbox.immediate_dispatch.outcome` (`published`, `failed`, `skipped`, `timed_out`) |
| `LiteBus.Outbox` | `litebus.outbox.immediate_dispatch.duration` | `LiteBusOutboxTelemetry.ImmediateDispatchDurationInstrumentName` | Histogram in seconds of immediate dispatch after one commit |
| `LiteBus.Outbox` | `litebus.outbox.immediate_dispatch.skipped_scheduled` | `LiteBusOutboxTelemetry.ImmediateDispatchSkippedScheduledInstrumentName` | One per immediate-addressed envelope staged with scheduled visibility, tagged with `litebus.contract.name` |
| `LiteBus.Outbox` | `litebus.outbox.diagnostics.unavailable` | `LiteBusOutboxTelemetry.DiagnosticsUnavailableInstrumentName` | Queue depth probe failed against the backing store |
| `LiteBus.Outbox` | `litebus.outbox.queue.depth` | `LiteBusOutboxTelemetry.QueueDepthInstrumentName` | Observable gauge with tag `litebus.outbox.status` |
| `LiteBus.Outbox` | `litebus.outbox.processor.state` | `LiteBusOutboxTelemetry.ProcessorStateInstrumentName` | Same encoding as inbox processor state |
| `LiteBus.Outbox` | `litebus.outbox.processor.lease_lost` | `LiteBusOutboxTelemetry.ProcessorLeaseLostInstrumentName` | Incremented when outbox lease renewal fails during publication |
| `LiteBus.Outbox` | `litebus.outbox.cleanup.errors` | `LiteBusOutboxTelemetry.CleanupErrorInstrumentName` | Incremented when outbox retention cleanup fails |
| `LiteBus.Outbox` | `litebus.outbox.processor.dispatch_duration` | `LiteBusOutboxTelemetry.ProcessorDispatchDurationInstrumentName` | Histogram in milliseconds per publication attempt |
| `LiteBus.Outbox` | `litebus.outbox.processor.leases_acquired` | `LiteBusOutboxTelemetry.ProcessorLeasesAcquiredInstrumentName` | Sum of outbox messages leased at the start of a pass |
| `LiteBus.Outbox` | `litebus.outbox.processor.persist_rejected` | `LiteBusOutboxTelemetry.ProcessorPersistRejectedInstrumentName` | Terminal persist rejected an update because the lease was lost |
| `LiteBus.Outbox` | `litebus.outbox.reaction_retry.retries` | `LiteBusOutboxTelemetry.ReactionRetryInstrumentName` | One per in-dispatch reaction retry scheduled after a storage conflict |
| `LiteBus.Outbox` | `litebus.outbox.reaction_retry.exhausted` | `LiteBusOutboxTelemetry.ReactionRetryExhaustedInstrumentName` | One per dispatch where a storage conflict met no further in-dispatch retry |
| `LiteBus.Auditing` | `litebus.audit.write.failures` | `LiteBusAuditingTelemetry.WriteFailuresInstrumentName` | Counter of audit records that could not be written, unit `{record}`, with tags `litebus.audit.outcome` and `litebus.audit.action` |
| `LiteBus.Saga` | `litebus.saga.started` | `LiteBusSagaTelemetry.StartedInstrumentName` | Counter incremented when a saga instance starts, tagged with the saga definition |
| `LiteBus.Saga` | `litebus.saga.step.completed` | `LiteBusSagaTelemetry.StepCompletedInstrumentName` | Counter incremented when a saga orchestration step completes, tagged with the saga definition and step key |
| `LiteBus.Saga` | `litebus.saga.held` | `LiteBusSagaTelemetry.HeldInstrumentName` | Counter incremented when a saga instance is held for a later wakeup, tagged with the saga definition and reason |
| `LiteBus.Saga` | `litebus.saga.completed` | `LiteBusSagaTelemetry.CompletedInstrumentName` | Counter incremented when a saga instance completes, tagged with the saga definition |
| `LiteBus.Saga` | `litebus.saga.faulted` | `LiteBusSagaTelemetry.FaultedInstrumentName` | Counter incremented when a saga instance ends with a failure, tagged with the saga definition and reason |
| `LiteBus.Transport` | `litebus.transport.circuit_breaker.open` | `LiteBusTransportTelemetry.CircuitBreakerOpenInstrumentName` | `1` when any publisher circuit is open or half-open, with tag `litebus.transport.broker` |
| `LiteBus.Transport` | `litebus.transport.circuit_breaker.failure_count` | `LiteBusTransportTelemetry.CircuitBreakerFailureCountInstrumentName` | Current failure sum across publisher destinations, with tag `litebus.transport.broker` |
| `LiteBus.Transport` | `litebus.transport.circuit_breaker.failure_recorded` | `LiteBusTransportTelemetry.CircuitBreakerFailureRecordedInstrumentName` | One per failure recorded while the circuit is closed, with no tags |
| `LiteBus.Transport` | `litebus.transport.circuit_breaker.opened` | `LiteBusTransportTelemetry.CircuitBreakerOpenedInstrumentName` | One per circuit opening after reaching the failure threshold, with no tags |
| `LiteBus.Transport.AzureServiceBus` | (reserved) | | Adapter meter identity for custom instrumentation |
| `LiteBus.Transport.AwsSqs` | (reserved) | | Adapter meter identity for custom instrumentation |
| `LiteBus.Transport.Kafka` | (reserved) | | Adapter meter identity for custom instrumentation |
| `LiteBus.Transport.InMemory` | (reserved) | | Adapter meter identity for test and CI transports |

Mediation also emits one span per message on the `LiteBus.Mediation` activity source. The span is named `mediate {MessageType}` and tagged with `litebus.message` and `litebus.outcome`, plus `litebus.code` when a decision supplied one. One command batch emits one `litebus.mediation.batch` span (`LiteBusMediationTelemetry.BatchActivityName`) on the same source; each command's `mediate {MessageType}` span is its child, and the batch span carries `litebus.batch.outcome` (`LiteBusMediationTelemetry.BatchOutcomeAttributeName`) with `committed` or `rolled_back`. Only a `Failed` outcome sets the error status. Denials and validation refusals keep a success status so error views show faults only. Per-stage child spans are opt-in through `MediationTelemetryOptions.StageSpans`, because mediation volume is orders of magnitude above durable-processing volume.

Internal processor instrumentation (`InboxProcessorTelemetry`, `OutboxProcessorTelemetry`) records the processor pass counters below. The names are stable for metric export but are not public constants. Dashboards may reference them, but renames are not governed by the public instrument contract until the names are promoted to `LiteBusInboxTelemetry` or `LiteBusOutboxTelemetry`.

| Meter | Instrument | Description |
| --- | --- | --- |
| `LiteBus.Inbox` | `litebus.inbox.processor.passes` | One increment per processor pass |
| `LiteBus.Inbox` | `litebus.inbox.processor.succeeded` | Envelopes marked completed during a pass |
| `LiteBus.Inbox` | `litebus.inbox.processor.failed` | Envelopes scheduled for retry during a pass |
| `LiteBus.Inbox` | `litebus.inbox.processor.dead_lettered` | Envelopes moved to dead letter during a pass |
| `LiteBus.Inbox` | `litebus.inbox.processor.loop_errors` | Unhandled exceptions caught by the processor background loop |
| `LiteBus.Outbox` | `litebus.outbox.processor.passes` | One increment per processor pass |
| `LiteBus.Outbox` | `litebus.outbox.processor.published` | Messages marked published during a pass |
| `LiteBus.Outbox` | `litebus.outbox.processor.failed` | Messages scheduled for retry during a pass |
| `LiteBus.Outbox` | `litebus.outbox.processor.dead_lettered` | Messages moved to dead letter during a pass |
| `LiteBus.Outbox` | `litebus.outbox.processor.loop_errors` | Unhandled exceptions caught by the processor background loop |

Framework-neutral diagnostic probes use `IDiagnosticCheck` and `LiteBusHostManifest`. Applications map probe results to health endpoints or custom sinks. For probe registration, run budgets, and meter export, see [Diagnostics and Health](../operations/diagnostics-and-health.md).

## Next

- [Package and Feature Index](packages.md): the package behind each role and adapter in the tables above.
- [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md): the container adapters, manifest bridge, and meter registration.
- [Limits and Opt-in Boundaries](limits.md): guarantees that hold only after you register the matching store, dispatcher, or transport.
- [Glossary](glossary.md): the fixed vocabulary for pipeline, durable, and registration terms.
