# Architecture

LiteBus mediates commands, queries, and events inside a process, and it stores durable work through separate **Storage**, **Dispatch**, and **Ingress** adapters. Broker SDKs stay outside the mediator packages. This page maps each package to its dependency role and processing axis.

> **This page is for** developers who compose LiteBus modules and select storage, dispatch, and transport adapters.
>
> **After reading it** you can map each package to its dependency role and processing axis. Continue with the [Dependency Graph](dependency-graph.md).

## Architecture Roles

| Role | Responsibility | Main packages |
| --- | --- | --- |
| Platform contracts | Container-neutral modules, dispatch scope, and transport contracts | `LiteBus.Runtime.Abstractions`, `LiteBus.Transport.Abstractions` |
| Mediation contracts | Message and semantic handler contracts | `LiteBus.Messaging.Abstractions`, command/query/event abstractions |
| Durable contracts | Durable metadata, leases, processor hooks, and axis contracts | `LiteBus.DurableMessaging.Abstractions`, `LiteBus.Inbox.Abstractions`, `LiteBus.Outbox.Abstractions`, `LiteBus.Saga.Abstractions`, `LiteBus.Projections.Abstractions` |
| Core implementations | Module runtime, mediation, semantic mediators, and durable processors | `LiteBus.Runtime`, `LiteBus.Messaging`, `LiteBus.Commands`, `LiteBus.Queries`, `LiteBus.Events`, `LiteBus.Inbox`, `LiteBus.Outbox`, `LiteBus.Saga`, `LiteBus.Auditing`, `LiteBus.Projections`, `LiteBus.Transport` |
| Technology adapters | Broker and persistence SDK ownership | `LiteBus.Transport.*`, `LiteBus.Storage.PostgreSql`, `LiteBus.Storage.EntityFrameworkCore`, `LiteBus.Storage.Sqlite`, `LiteBus.Auditing.Anchors.*` |
| Feature bridges | Storage, dispatch, ingress, saga-to-inbox mapping, and the recurring command host | `LiteBus.Inbox.*`, `LiteBus.Outbox.*`, `LiteBus.Saga.InboxIntegration`, `LiteBus.Saga.Storage.*` adapters, `LiteBus.Saga.OutboxIntegration`, `LiteBus.Auditing.Storage.*` adapters, `LiteBus.Projections.Storage.*` adapters, `LiteBus.Commands.Recurring` |
| Host adapters | DI, hosting, telemetry, health, and ASP.NET Core mapping | `LiteBus.Runtime.Extensions.*`, `LiteBus.*.Extensions.*`, `LiteBus.Extensions.*` |
| Consumer tooling | Analyzer and application test support | `LiteBus.Analyzers`, `LiteBus.Testing`, `LiteBus.Testing.Mediation`, `LiteBus.Testing.Transport`, `LiteBus.Testing.DurableMessaging`, `LiteBus.Testing.Hosting`, `LiteBus.Testing.Projections`, `LiteBus.Storage.Testing` |

## Startup Model

Call the single `AddLiteBus(Action<ILiteBusBuilder>)` entry point and configure package extensions on `ILiteBusBuilder`. The builder exposes only `Modules`. Normal application code uses package-owned extensions such as `AddMessaging`, `AddCommands`, `AddInbox`, and `AddOutbox`. Advanced composition uses `builder.Modules` directly. Each module contributes dependency descriptors. The selected container adapter translates those descriptors into registrations.

`IModuleRegistry.BuildOrder()` resolves modules in topological order and freezes further registration. `AddLiteBus` calls `BuildOrder()` after the configuration callback returns.

A single generic-host orchestrator (`LiteBusHostOrchestrator`) runs manifest startup tasks and background services. Startup tasks run sequentially during `StartAsync`. Background loops start only after every startup task succeeds. When a startup task fails, host startup aborts and background services stay unstarted.

Core inbox and outbox modules register writers and processors only. Storage, dispatch, and ingress are separate registrations. When the processor is enabled without exactly one dispatcher, module `Build` throws `DurableStorageConfigurationException` during `AddLiteBus`, before any host startup task runs.

Microsoft DI and Autofac each provide one `IMessageDispatchScopeFactory`. When no dispatch-scope adapter is registered, messaging composition throws. When root-provider dispatch is acceptable, a manual host can select `RootMessageDispatchScopeFactory` explicitly.

## Mediation Pipeline

Commands, queries, and events travel through the messaging layer, and each kind enforces its own handler rule.

| Message kind | Entry point | Handler rule |
| --- | --- | --- |
| Command without result | `ICommandMediator.SendAsync(ICommand)` | exactly one main handler |
| Command with result | `ICommandMediator.SendAsync(ICommand<TResult>)` | exactly one main handler |
| Query | `IQueryMediator.QueryAsync` | exactly one main handler |
| Stream query | `IQueryMediator.StreamAsync` | exactly one stream handler |
| Event | `IEventMediator.PublishAsync` | zero or more handlers |

Pre-handlers, post-handlers, and error handlers run around the main handler. You order event handlers by priority. They run sequentially or concurrently.

## API Model Conventions

LiteBus names public value objects and operation inputs with a fixed suffix taxonomy (`*Item`, `*Metadata`, `*Request`, `*Settings`, `*Options`, and related patterns). Durable writers accept `InboxAcceptItem` / `OutboxEnqueueItem` with per-message metadata. Mediation keeps `*Settings` for per-invocation pipeline tuning.

The [API Design Reference](api-design.md) defines the suffix taxonomy, CLR shapes, package placement, writer signatures, parameter budget, and mapping boundaries used by public APIs.

The [Mediation Layer Design Rules](mediation-design.md) define the stage model, contract shapes, vocabulary, and the point at which each class of configuration error is rejected. Read that page before you add a pipeline stage, a role, or an axis.

## Feature Design Rules

Every feature follows the same rules, so a new product's needs fit through extension rather than a change to the core:

- **Each value is decided at the latest stage that can know it.** The deployment shape is set at composition, a message type's intent in its declaration, and the caller, tenant, clock and data at evaluation.
- **Each built-in behavior is a port with a registered default.** It is resolved from the mediation scope per evaluation, is asynchronous, and receives the evaluation context.
- **One conflict rule covers every registry.** An identical repeat is a no-op, a conflicting repeat fails composition naming both sources, and `Replace` overrides deliberately.
- **A configuration fault is never a refusal.** It ends the mediation as `Failed` through `MessageFaultException` and maps to HTTP 500.
- **Work LiteBus starts is a root mediation.** It has a declared identity and a `Cause` (correlation and causation), and never inherits the ambient context of whatever triggered it. `Parent` means synchronous nesting only.
- **A feature that persists state is store-neutral.** It defines a storage port, proven by shared contract tests and implemented by one thin adapter per store.
- **Nothing fails silently, and composition explains itself.** The composition model lists where each declaration came from and which implementation each port uses.

`AGENTS.md` holds the full rule list that contributors and agents apply.

## Storage Axis

A storage adapter implements a set of small store interfaces against one logical table or DbSet. PostgreSQL, EF Core, SQLite, and InMemory implementations register one singleton instance for all roles on that store. The Marten outbox store (`LiteBus.Outbox.Storage.Marten`) is a PostgreSQL-backed outbox facade over the PostgreSQL outbox implementation.

### Implementation Invariants

- When status is processing or publishing, `IsAvailable` must check that `LeaseExpiresAt is not null`.
- When the schema contains `trace_context`, every layer must carry it: envelopes, adapter mappings, SQL, and lease rows.

```text
Accept path (auto-commit)
  IInbox.AcceptAsync(InboxAcceptItem) / IOutbox.EnqueueAsync(OutboxEnqueueItem)
    -> singleton IInboxStore / IOutboxStore (commits immediately)

Accept path (participates in caller transaction)
  ITransactionalInbox.AcceptAsync(InboxAcceptItem) / ITransactionalOutbox.EnqueueAsync(OutboxEnqueueItem)
    or ITransactionalInbox<TContext> / ITransactionalOutbox<TContext> (EF)
    -> bound ITransactionalInboxStore / ITransactionalOutboxStore
    -> persisted InboxEnvelope / OutboxEnvelope when caller commits
    See [Transactional messaging writes](../reliable-messaging/transactional-writes.md).

Process path
  IInboxProcessor / IOutboxProcessor
    -> IInboxLeaseStore / IOutboxLeaseStore.LeasePendingAsync
    -> dispatch leased envelope
    -> IInboxStateWriter / IOutboxStateWriter.PersistAsync (completed, retry, dead-letter)

Operations path
  IInboxDeadLetterStore / IOutboxDeadLetterStore (manual replay)
  IInboxRetentionStore / IOutboxRetentionStore (delete aged terminal rows)
  IInboxDiagnosticsStore / IOutboxDiagnosticsStore (status counts)
```

```mermaid
flowchart LR
  subgraph accept [Accept]
    W["IInbox / IOutbox (InboxAcceptItem / OutboxEnqueueItem)"]
    S[(IInboxStore / IOutboxStore)]
    W --> S
  end

  subgraph process [Process]
    P[IInboxProcessor / IOutboxProcessor]
    L[IInboxLeaseStore / IOutboxLeaseStore]
    ST[IInboxStateWriter / IOutboxStateWriter]
    P --> L
    P --> ST
  end

  subgraph ops [Operations]
    DL[IInboxDeadLetterStore / IOutboxDeadLetterStore]
    RT[IInboxRetentionStore / IOutboxRetentionStore]
    DG[IInboxDiagnosticsStore / IOutboxDiagnosticsStore]
  end

  S --> L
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

### Composite Store Roles

Callers that depend on one concern use the fine-grained interfaces. Composite roles group the interfaces that processors and operator tooling need:

| Composite role | Extends | Used by |
| --- | --- | --- |
| `IInboxProcessingStore` | `IInboxLeaseStore`, `IInboxStateWriter` | `PipelinedInboxProcessor` |
| `IInboxOperationsStore` | dead-letter, retention, diagnostics, query, purge roles | `IInboxManager`, retention and cleanup services |
| `IOutboxProcessingStore` | `IOutboxLeaseStore`, `IOutboxStateWriter` | `PipelinedOutboxProcessor` |
| `IOutboxOperationsStore` | dead-letter, retention, diagnostics, query, purge roles | `IOutboxManager`, retention and cleanup services |

PostgreSQL, EF Core, and SQLite stores implement all roles on one implementation class. InMemory stores do the same for tests. The Marten outbox store delegates to the PostgreSQL-backed outbox implementation.

### Retention Cutoff Semantics

Retention deletes terminal rows by finish time, not by accept time. Cleanup calls `IInboxRetentionStore.DeleteCompletedOlderThanAsync` and `IOutboxRetentionStore.DeletePublishedOlderThanAsync` with a cutoff, and the store compares that cutoff against the effective terminal timestamp. See [Message States and Alerting](../operations/message-states.md#retention-cutoff) for the per-axis expressions and the cleanup loop contract.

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

## Transport Platform

Broker clients implement `ITransportPublisher` and `IMessageConsumer` from `LiteBus.Transport.Abstractions`. Shared dispatch logic lives in `LiteBus.Inbox.Dispatch` and `LiteBus.Outbox.Dispatch`. Broker transports are root modules that dispatch and ingress adapters share. Shared circuit breaker metrics live in `LiteBus.Transport`. Header value parsing lives in `LiteBus.Transport.Abstractions`. Envelope header mapping lives in the dispatch and ingress adapter packages.

| Package | Role | Broker | Destination mapping |
| --- | --- | --- | --- |
| `LiteBus.Transport.Amqp` | Technology adapter | RabbitMQ | Publish: `Destination` = exchange, `Route` = routing key. Consume: `Destination` = queue name, `Route` = routing key |
| `LiteBus.Transport.AzureServiceBus` | Technology adapter | Azure Service Bus | `Destination` = queue or topic; `Route` = subject |
| `LiteBus.Transport.AwsSqs` | Technology adapter | Amazon SQS | `Destination` = queue URL |
| `LiteBus.Transport.InMemory` | Technology adapter | `System.Threading.Channels` | `Destination` = logical queue name |
| `LiteBus.Transport.Kafka` | Technology adapter | Apache Kafka (Confluent) | `Destination` = topic; `Route` = record key |

Register one transport module per process. Each module registers `ITransportPublisher`, `IMessageConsumer`, and destination-scoped publisher circuit breakers exposed through the shared `LiteBus.Transport` metrics.

```csharp
services.AddLiteBus(bus =>
{
    bus.AddAmqpTransport(new AmqpConnectionOptions
    {
        Uri = new Uri(configuration["Amqp:Uri"]!)
    });
    bus.AddMessaging(_ => { });

    bus.AddInbox(inbox => inbox.UseAmqpDispatch(options =>
    {
        options.DefaultDestination = "orders.commands";
    }));

    bus.AddOutbox(outbox => outbox.UseAmqpDispatch(options =>
    {
        options.DefaultDestination = "orders.events";
    }));
});
```

### Kafka At-Least-Once Semantics

`LiteBus.Transport.Kafka` uses manual offset commit. `TransportMessage.AcceptAsync` commits the consumed offset. `ReturnToQueueAsync` seeks the consumer back to the failed offset before the next read so the record is retried in-session. `DiscardAsync` commits the offset so poison deliveries are skipped without blocking the consume loop.

Kafka has no queue-style lease equivalent. Pair Kafka ingress with inbox idempotency keys. Treat handlers as idempotent.

### Transport Resilience Capability Matrix

Hosts that use `IMessageConsumer` directly run through `TransportConsumerHandlerInvoker`, which returns failed deliveries to the broker and continues the consume loop. Inbox ingress applies its own poison, retry, and dead-letter policy on top of transport deliveries. See [Production Runbook](../operations/runbook.md#handle-broker-ingress-failure) for the per-adapter acknowledgement, requeue, and recovery behavior.

### Poison Message Handling

Consumers that use the transport directly requeue handler exceptions indefinitely unless the handler calls `DiscardAsync`. Inbox ingress requeues transient accept failures and discards poison and contract failures per `IngressAckPolicy`. See [Production Runbook](../operations/runbook.md#poison-messages) for the per-host policy and operator guidance.

### AMQP Transport Bootstrap

`AddAmqpTransport` registers the single root `AmqpTransportModule`. `UseAmqpDispatch` and `UseAmqpIngress` only configure feature bridges. Their modules declare `IRequires<AmqpTransportModule>`, so composition rejects a missing root transport before any module builds. Kafka, AWS SQS, Azure Service Bus, and in-memory adapters use the same ownership rule.

For same-level children, the inbox composite orders storage first, dispatcher second, then ingress. Static module dependencies take precedence when topological sorting requires a lower-level transport module first.

### Dispatch Tracing

Each transport publisher emits `send {destination}` producer activities. `TransportConsumerHandlerInvoker` emits `process {destination}` consumer activities. Both use the `LiteBus.Transport` activity source and the OpenTelemetry messaging attributes documented in [Transport Tracing](../catalog/transport/tracing.md). Register the source with `AddLiteBusTransportInstrumentation()`.

## Dispatch Axis

A dispatch adapter executes the side effect for a leased envelope. Core processors call `IInboxDispatcher.DispatchAsync` or `IOutboxDispatcher.DispatchAsync`. They record success, or failure when the call throws.

```text
Inbox processor
  -> IInboxDispatcher.DispatchAsync(InboxEnvelope)
     -> Inbox.Dispatch.InProcess: deserialize, require ICommand, ICommandMediator.SendAsync
     -> Inbox.Dispatch + *.Dispatch.Amqp / *.Dispatch.InMemory: publish via ITransportPublisher

Outbox processor
  -> IOutboxDispatcher.DispatchAsync(OutboxEnvelope)
     -> Outbox.Dispatch.InProcess: deserialize, IEventMediator.PublishAsync
     -> Outbox.Dispatch + *.Dispatch.Amqp / *.Dispatch.InMemory: publish via ITransportPublisher with contract headers
```

```mermaid
flowchart TB
  IP[IInboxProcessor]
  ID[IInboxDispatcher]
  INPROC[CommandInboxDispatcher]
  AMQPI[TransportInboxDispatcher + AmqpTransport]
  IP --> ID
  ID --> INPROC
  ID --> AMQPI

  OP[IOutboxProcessor]
  OD[IOutboxDispatcher]
  OUTINPROC[EventOutboxDispatcher]
  AMQPO[TransportOutboxDispatcher + AmqpTransport]
  OP --> OD
  OD --> OUTINPROC
  OD --> AMQPO
```

Register exactly one dispatcher per durable path. Module `Build` throws `DurableStorageConfigurationException` during `AddLiteBus` when the processor is enabled without exactly one dispatcher, before any host startup task runs.

## Processor Pipeline

Inbox and outbox use `PipelinedInboxProcessor` and `PipelinedOutboxProcessor` exclusively. Each pass leases a batch and fans envelopes to `DispatcherConcurrency` workers. While workers dispatch, the processor renews leases on a heartbeat interval. It persists terminal outcomes immediately.

Each acquisition increments `lease_generation`. Renewal and terminal persistence require both the current owner and generation. An earlier attempt therefore cannot complete after expiry and reacquisition, even when the configured owner label is unchanged. Direct PostgreSQL and relational EF Core stores use database time for lease eligibility and expiry. In-memory stores use the supplied `TimeProvider` for deterministic tests.

### Pass Abort vs Per-Message Persistence

Outcomes are isolated per envelope. One worker records its outcome, continues with the next leased message, and persists terminal outcomes under the same per-message rule. When `PersistTerminalOutcomeAsync` throws for one envelope, `PipelinedMessageProcessor` logs the failure and continues the pass so sibling workers finish the remaining batch. The failed envelope keeps its active lease until expiration and becomes eligible for a later pass.

Pass-level abort still applies to leasing, channel fan-out, and cooperative shutdown. `OperationCanceledException` from the pass cancellation token stops the worker without swallowing the cancellation. Uncaught exceptions from `DispatchEnvelopeAsync` still propagate from the worker. Unless they match the lease-loss cancellation pattern handled in `RunWorkerAsync`, they can fault the pass.

| Option | Default | Role |
| --- | --- | --- |
| `DispatcherConcurrency` | `1` | Parallel dispatch workers per processor instance |
| `LeaseHeartbeatInterval` | 15 seconds | Renews active leases during slow handlers (must be `<= LeaseDuration / 2`) |
| `HonorShutdownTokenOnPersist` | `false` | When `false`, terminal `PersistAsync` uses `CancellationToken.None`. When `true`, it passes the shutdown token, which drains faster but risks duplicate dispatch |
| `HookFailurePolicy` | Dispatcher-specific | Transport outbox dispatch defaults to `CompleteDespiteHookFailure`. In-process outbox and inbox processors default to `DeadLetter`. See [Outbox](../reliable-messaging/outbox.md) and [Inbox](../reliable-messaging/inbox.md). |
| `TenantId` | `null` | Limits leasing to one tenant partition |

`IProcessorEnvelopeHook` implementations from `LiteBus.DurableMessaging.Abstractions` run around each leased envelope. Inbox and outbox map envelopes through adapters. `EnableSaga()` registers saga hooks without coupling `LiteBus.Saga` to inbox abstractions.

When your handlers are safe to run in parallel, set `DispatcherConcurrency` above `1`. Background services create a per-message DI scope so scoped handlers (for example `DbContext`) resolve correctly.

### Delivery Semantics (At-Least-Once)

Durable paths guarantee at-least-once execution and publication, not exactly-once side effects. Make your handlers, dispatchers, and downstream consumers idempotent or deduplicate with `IdempotencyKey` and application logic. A crash between the external side effect and the terminal persist can produce duplicates. Outbox processors publish through `IOutboxDispatcher` before the terminal persist, so a crash or skipped persist after broker ack can republish the same envelope on lease reclaim.

### Transactional EF Behavior

Idempotency keys are scoped per tenant across in-memory, EF Core, SQLite, and PostgreSQL stores. The same key under different `tenant_id` values persists independently. Null or whitespace tenants normalize to an empty string. On the transactional EF path, duplicate `message_id` or `(tenant_id, idempotency_key)` conflicts cause `SaveChanges` to fail and roll back the entire unit of work. Provider-specific upsert for silent idempotent inserts is not shipped. See [Roadmap](../roadmap/README.md).

### Encryption Rotation

`IPayloadEncryptor` key rotation is an application responsibility. LiteBus stores ciphertext as opaque bytes. Plan re-encryption or multi-key decrypt outside the framework. See [Security and Tenancy](../operations/security-and-tenancy.md#key-rotation) for the operator procedure.

### Instrument Stability

Public `const` instrument and activity names on `LiteBusMediationTelemetry`, `LiteBusInboxTelemetry`, `LiteBusOutboxTelemetry`, `LiteBusInboxIngressTelemetry`, `LiteBusTransportTelemetry`, and adapter meter types are part of the consumer contract. Renames or removals are breaking changes. Processor pass counters listed in the internal-only catalog above are stable implementation details until they are promoted to public constants on the matching telemetry type.

## Ingress Axis

Ingress adapters accept messages from external transports and write them through `IInbox.AcceptAsync`. They do not execute handlers directly.

```text
AMQP queue
  -> TransportInboxIngressConsumer (IBackgroundService)
  -> TransportInboxIngressHandler maps TransportMessage headers + body to InboxAcceptItem
    -> IInbox.AcceptAsync(InboxAcceptItem)
    -> ack/nack on store acceptance

Later (same process or fleet)
  -> IInboxProcessor
    -> IInboxDispatcher (typically InProcess)
    -> handler execution
```

```mermaid
flowchart LR
  Q[AMQP queue]
  IG[Inbox.Ingress.Amqp]
  IB[IInbox.AcceptAsync]
  ST[(Inbox store)]
  PR[IInboxProcessor]
  DS[IInboxDispatcher]

  Q --> IG --> IB --> ST
  ST --> PR --> DS
```

Ingress depends on inbox core and a registered `IMessageConsumer` implementation. It references storage only through `IInbox`, as DI provides it.

## End-to-End Pipeline Example

A common integration flow combines ingress, command dispatch, domain logic, outbox storage, and AMQP publication:

```text
External producer
  -> AMQP -> Ingress -> IInbox -> store
  -> InboxProcessor -> Command dispatcher -> command handler
  -> handler writes domain state + IOutbox.EnqueueAsync in same DB transaction
  -> OutboxProcessor -> Amqp dispatcher -> integration exchange
```

Make handlers and dispatch targets idempotent. Inbox and outbox provide at-least-once behavior, not exactly-once side effects.

## Durable Messaging Glossary

| Term | Meaning |
| --- | --- |
| `InboxStatus.Pending` | Accepted and waiting for a processor lease. |
| `InboxStatus.Processing` | Leased by one worker; dispatch is in progress or the lease has not yet expired. |
| `InboxStatus.Completed` | Handler finished successfully; row is terminal until retention deletes it. |
| `InboxStatus.Failed` | Dispatch threw; eligible for retry after the visible-after timestamp. |
| `InboxStatus.DeadLettered` | Retry policy exhausted or manually moved aside; use `IInboxDeadLetterStore.RequeueAsync` to replay. |
| `OutboxStatus.Pending` | Enqueued and waiting for a publisher lease. |
| `OutboxStatus.Publishing` | Leased by one publisher; dispatch is in progress or the lease has not yet expired. |
| `OutboxStatus.Published` | Published successfully; row is terminal until retention deletes it. |
| `OutboxStatus.Failed` | Publication threw; eligible for retry after the visible-after timestamp. |
| `OutboxStatus.DeadLettered` | Retry policy exhausted or manually moved aside; use `IOutboxDeadLetterStore.RequeueAsync` to replay. |
| Lease | Temporary row ownership recorded by `IInboxLeaseStore` or `IOutboxLeaseStore`. A lease sets owner identity, expiration time, and attempt count. Other workers must not receive the same envelope while the lease is active. Expired leases become eligible again, which gives crash recovery without exactly-once guarantees. |
| At-least-once | Inbox and outbox may deliver the same logical message more than once after worker failure, lease expiry, or broker redelivery. Handlers, dispatchers, and downstream consumers must be idempotent or deduplicate with `Idempotency` on `InboxAcceptMetadata` / `OutboxEnqueueMetadata`. |

## Contracts and Serialization

Stored rows contain contract name, contract version, and serialized payload. The default registry maps concrete CLR types to names and versions. The default serializer uses `System.Text.Json` with web defaults.

When each closed type has a registered contract, closed generic messages are supported. Open generic contracts are rejected.

## Saga Orchestration

Integrate saga through `inbox.EnableSaga(...)` from `LiteBus.Saga.InboxIntegration`. `SagaModuleBuilder` owns exactly one explicit storage module. Call `UseInMemoryStorage()` for tests or select a persistence adapter. When storage is missing or duplicated, composition throws.

| Package | Role | Responsibility |
| --- | --- | --- |
| `LiteBus.DurableMessaging.Abstractions` | Durable contracts | `IProcessorEnvelopeHook`, durable metadata, retry, and lease contracts |
| `LiteBus.Saga.Abstractions` | Durable contracts | `ISagaStore`, `ISagaContext`, saga state registry |
| `LiteBus.Saga` | Core implementation | `SagaProcessorHook`, `SagaModule`, and `SagaModuleBuilder` |
| `LiteBus.Saga.InboxIntegration` | Feature bridge | Nested `EnableSaga(...)` on `InboxModuleBuilder` |
| `LiteBus.Saga.Storage.PostgreSql` | Feature bridge | PostgreSQL saga instance persistence |
| `LiteBus.Saga.OutboxIntegration` | Feature bridge | Outbox-backed saga step dispatch and wakeup scheduling |
| `LiteBus.Saga.Storage.Marten` | Feature bridge | Marten saga instance persistence |
| `LiteBus.Saga.Storage.EntityFrameworkCore` | Feature bridge | EF Core saga instance persistence |
| `LiteBus.Saga.Storage.Sqlite` | Feature bridge | SQLite saga instance persistence |

```csharp
builder.AddMessaging(_ => { });
builder.AddInbox(inbox =>
{
    inbox.Contracts.Register<AdvanceOrderSagaCommand>("orders.saga.advance", 1);
    inbox.EnableSaga(saga =>
    {
        saga.RegisterState<OrderSagaState>("orders.saga");
        saga.MapContract("orders.saga.advance", "orders.saga");
        saga.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
    });
});
```

Saga state centers on commands. `LiteBus.Saga.Abstractions` references command contracts. You own state POCOs and completion rules.

Register an orchestrated step flow with `SagaModuleBuilder.AddOrchestrator<TOrchestrator, TState, TTrigger>()`. The `ISagaOrchestrator<TState, TTrigger>` contract exposes ordered `SagaStep<TState>` values, and each step invokes its participant command through the command mediator. Delayed resume runs through `ISagaScheduler.ScheduleAfterAsync`, which the outbox integration in `LiteBus.Saga.OutboxIntegration` implements so wakeups are stored as outbox work instead of in-process timers.

### Concurrency and Scope

The processor registers `SagaExecutionContext` as a singleton and scopes the instance per dispatch for the before, dispatch, and after flow. Optimistic concurrency uses versioned saves. A dirty-state conflict propagates as `SagaConcurrencyException` because the hook cannot safely merge arbitrary handler-owned state with a concurrent update. Completion-only conflicts may reload and retry up to three attempts because completion is idempotent.

Inbox terminal persistence and saga save are separate steps, so handlers must tolerate at-least-once redelivery. A single transaction for inbox terminal state and saga persistence is not part of the current store contract (see the [Saga](../reliable-messaging/saga.md) durability model).

## Message Registry Lifecycle

LiteBus creates one `IMessageRegistry` per `IModuleConfiguration` instance during `AddLiteBus`. Modules register message and handler types at compose time through `MessageModule` and semantic module builders. The registry is not process-wide. Tests and hosts each get an isolated instance. Do not call `IMessageWriter.Register` at runtime in application code. Register types during module `Build()` or through `RegisterFromAssembly` on module builders.

## Payload Encryption and Tenant Isolation

`IPayloadEncryptor` protects serialized payload bodies at rest. Register it through `UsePayloadEncryption()` on inbox and outbox module builders. Contract name and version remain plaintext so leasing, routing, and diagnostics continue to work.

When registered, `ITenantRoutingStrategy.ResolveRoute` computes a transport publish route from tenant metadata. Processor leasing is a separate durable concern. Set `TenantScope` on accept or enqueue metadata and `TenantId` on processor options to scope lease queries in PostgreSQL, EF Core, SQLite, and InMemory stores.

```csharp
inbox.UsePayloadEncryption(myEncryptor);
outbox.UsePayloadEncryption(myEncryptor);

inbox.UseProcessorOptions(new InboxProcessorOptions { TenantId = "tenant-a" });
inbox.UseAmqpDispatch(options =>
{
    options.DefaultDestination = "commands";
});
```

## Module Composition

Parent modules use `ICompositeModule` to declare storage, dispatch, ingress, and saga children. Child membership is collected before build. `BuildOrder()` validates every `IRequires<TModule>` edge, inserts composite children, and topologically sorts the complete graph before any `Build()` call. Configuration context stores shared configuration objects only. Calling an `Add*` registration extension twice configures the same module again instead of registering a second one, so each application module adds to one composition; registering the same module type twice through `Modules.Register` directly still throws `LiteBusConfigurationException` at compose time. See [Application Modules](application-modules.md).

Register adapters inside the parent builder:

```csharp
builder.Services.AddLiteBus(builder =>
{
    builder.AddAmqpTransport(new AmqpConnectionOptions
    {
        Uri = new Uri(configuration["Amqp:Uri"]!)
    });
    builder.AddMessaging(_ => { });
    builder.AddInbox(inbox =>
    {
        inbox.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
        inbox.UseAmqpDispatch(options =>
        {
            options.DefaultDestination = "commands";
        });
        inbox.EnableInboxProcessor();
    });
});
```

Do not add top-level `IModuleRegistry` shortcuts that bypass the parent builder. Storage and dispatcher registration belongs on nested `Use*` extensions.

### Composition Checks

Composition rejects configurations that would silently do the wrong thing at runtime. Immediate dispatch without per-handler delivery rejects handler-level attributes: when `EnableImmediateDispatch` is set without per-handler delivery and any registered main handler class carries `[DispatchImmediately]`, composition throws `LiteBusConfigurationException` naming the handler types, because the attribute is ignored without per-handler envelopes. Call `EnablePerHandlerDelivery()` so each handler gets its own envelope, or move `[DispatchImmediately]` to the event type for event-level immediacy. An envelope addressed to an attributed event or handler that is staged with scheduled visibility is never dispatched immediately; the envelope factory writes a Debug log and adds 1 to the `litebus.outbox.immediate_dispatch.skipped_scheduled` counter tagged with `litebus.contract.name`, and the processor delivers the envelope on its normal pass.

In-process outbox dispatch treats an envelope with no handler as a failure unless the application acknowledges it. `AllowEnvelopesWithoutHandler(string reason)` on `InProcessOutboxDispatchOptionsBuilder` records the acknowledgement; the options keep a get-only `RequireHandler` and carry the reason as `MissingHandlerReason`. A startup task logs the reason at Warning level, and `LiteBusCompositionSummary` lists the relaxed safeguard, so the choice stays visible in production logs and in the startup summary.

Entity Framework Core storage modules verify their database context before serving traffic. The outbox and inbox EF Core storage modules register a startup task that resolves the configured `TContext` from a new scope and fails startup with a message naming the missing `AddDbContextFactory<TContext>` registration when it cannot be resolved. Resolving `ITransactionalOutbox<X>` for a context with no `UseDbContext<X>()` call throws `LiteBusConfigurationException` naming that call instead of failing on the first enqueue.

### Planned Capabilities

The [Roadmap](../roadmap/README.md) tracks per-contract retry classification, SQS FIFO and broker dead-letter integration, named bus instances, schema tooling, payload compression, and validation, authorization, and caching modules. Handler-level idempotency already ships. See [Idempotency](../concepts/idempotency.md). Store-side `visible_after` covers delayed processing. Broker-native delayed delivery is not part of the current API.

## Boundaries

- LiteBus mediates in process. Broker clients live in `LiteBus.Transport.*` adapter packages and are consumed by dispatch/ingress transport adapters.
- Core inbox and outbox do not reference Commands, Events, Npgsql, EF, or RabbitMQ.
- DI adapters translate descriptors. Mediator code does not depend on Microsoft DI or Autofac.
- `LiteBus.Analyzers` validates registration patterns at compile time without runtime coupling.

## Next

- [Dependency Graph](dependency-graph.md): package inventory and dependency roles
- [v6 Migration Guide](../migration/v6.md): historical upgrade steps
