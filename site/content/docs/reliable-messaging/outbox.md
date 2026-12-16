# Outbox

The outbox stores events for publication after a state change commits, so publication is atomic with the committed state change. A rolled-back change publishes nothing. A committed change keeps its stored event for later publication. This page is the contract and registration reference for the transport-neutral outbox core.

> **This page is for** developers who publish events that must survive a process crash.
>
> **After reading it** you can register contracts, storage, dispatch, and the processor for reliable publication. For the durable overview, start with [Reliable Messaging](README.md).

If your command handler must enqueue events in the same database transaction as domain persistence, read [Transactional Messaging Writes](transactional-writes.md) before choosing between `IOutbox` and `ITransactionalOutbox`.

## Core Module

`LiteBus.Outbox` is only transport-neutral orchestration. It registers:

| Service | Implementation | Role |
| --- | --- | --- |
| `IOutbox` | `Outbox` | Enqueue and serialize messages into storage |
| `IOutboxProcessor` | `PipelinedOutboxProcessor` | Lease due messages, dispatch, record retry or dead-letter state |
| `OutboxProcessorOptions` | options instance | Batch size, lease duration, retry policy |

Storage and dispatch register inside `AddOutbox` through `Use*` extensions.

## Contract

When a message must survive process failure and be published after the surrounding state change commits, use `IOutbox.EnqueueAsync`.

```csharp
public sealed record OrderSubmittedIntegrationEvent
{
    public required Guid OrderId { get; init; }
}

var receipt = await outbox.EnqueueAsync(
    OutboxEnqueueItem<OrderSubmittedIntegrationEvent>.From(
        new OrderSubmittedIntegrationEvent { OrderId = orderId },
        OutboxEnqueueMetadata.Immediate with
        {
            Identity = new MessageIdentity.Supplied(messageId),
            Target = new PublicationTarget.Topic("orders"),
            Trace = new MessageTrace.Correlated(correlationId),
        }),
    cancellationToken).ConfigureAwait(false);
```

When the store inserts a row, `receipt.Outcome` is `Enqueued`. When a duplicate message ID or tenant-scoped idempotency key resolves to an existing row, it is `AlreadyEnqueued`. The receipt confirms storage, not broker publication.

Under `IdempotencyConflictMode.Strict`, an identical replay still returns the existing row. Only a conflicting submission whose id, contract, payload, topic, handler, keys, correlation, causation, or tenant differs throws `IdempotencyConflictException`.

Register each stored message type in `IMessageContractRegistry` with a stable name and version, or apply `[MessageContract]` and call `RegisterFromAssembly` during module configuration.

### Item Factories

`OutboxEnqueueItem<TEvent>` carries static factories for common metadata shapes. Each factory starts from `OutboxEnqueueMetadata.Immediate` and sets one concern:

| Factory | Sets |
| --- | --- |
| `From(message)` | Default metadata |
| `From(message, metadata)` | Caller-supplied metadata |
| `ScheduledAt(message, visibleAfter)` | `MessageVisibility.At`: lease after an absolute UTC timestamp |
| `ScheduledAfter(message, delay)` | `MessageVisibility.After`: lease after a relative delay |
| `WithIdempotency(message, key)` | `Idempotency.Keyed`: insert-time deduplication key |
| `WithIdentity(message, messageId)` | `MessageIdentity.Supplied`: caller-owned message id |
| `WithTopic(message, topic)` | `PublicationTarget.Topic`: explicit publication topic |
| `FromAmbient(message)` | Ambient trace: `Workflow` or `Distributed` stamped from the ambient execution context |

```csharp
var item = OutboxEnqueueItem<OrderSubmittedIntegrationEvent>.ScheduledAfter(
    new OrderSubmittedIntegrationEvent { OrderId = orderId },
    TimeSpan.FromMinutes(30));

var receipt = await outbox.EnqueueAsync(item, cancellationToken).ConfigureAwait(false);
```

When one factory is not enough, compose concerns with `with` on the metadata record, as the first example shows.

### Propagating Trace from the Incoming Message

When a handler runs inside a mediation that replayed a stored envelope, `FromAmbient` stamps the new event with the incoming trace instead of leaving it untraced. The rule depends on the replay kind. For a handler of an inbox-dispatched command, the causation id becomes the incoming inbox message id, the correlation id carries over, and when the incoming envelope had no correlation id, it falls back to the incoming message id. For a handler of an outbox-dispatched event, no incoming message id is stored, so the ambient causation id (the envelope causation) is preserved and there is no envelope-id fallback for correlation. An ambient distributed trace context is preserved in both cases.

```csharp
var item = OutboxEnqueueItem<OrderSubmittedIntegrationEvent>.FromAmbient(
    new OrderSubmittedIntegrationEvent { OrderId = orderId });

var receipt = await outbox.EnqueueAsync(item, cancellationToken).ConfigureAwait(false);
```

This is explicit and opt-in. Unless the caller calls `FromAmbient`, nothing reads ambient state. Outside a mediation, the item is identical to `From(message)`, with `Trace` set to `MessageTrace.None`.

Only trace metadata is propagated. Tenant, visibility, and identity keep their `Immediate` defaults. `InboxAcceptItem<TMessage>.FromAmbient` is the inbox counterpart for handlers that accept a follow-up command.

A `MessageTrace.Distributed` context must be valid JSON text such as `{"traceparent":"00-..."}`. Anything else throws `ArgumentException` at creation on every provider. Pass a JSON object instead of a raw traceparent string.

### Ambient Trace Option

`UseAmbientTrace` applies `FromAmbient` semantics to every enqueue whose item trace is `MessageTrace.None`. Handlers that enqueue inside a mediation then propagate trace without calling `FromAmbient` on each item.

```csharp
builder.AddOutbox(outbox =>
{
    outbox.UseInMemoryStorage();
    outbox.UseAmbientTrace();
});
```

An explicit item trace always wins over the ambient value. The option only fills in `None`.

Outside a mediation, the ambient read yields none. The envelope is then identical to one enqueued without the option. Collected domain events staged through `StageCollectedEvents` stamp ambient trace under the same option.

### Ambient Tenant Option

`UseAmbientTenant` stamps the ambient execution identity tenant onto every staged envelope that carries `TenantScope.Unscoped`, without changing enqueue call sites:

```csharp
builder.AddOutbox(outbox =>
{
    outbox.UseInMemoryStorage();
    outbox.UseAmbientTenant();
});
```

An explicit `TenantScope.Isolated` value always wins over the ambient tenant. Outside a mediation, or when the ambient identity carries no tenant, the envelope stays `TenantScope.Unscoped`.

### Publication Targets

`OutboxEnqueueMetadata.Target` selects how dispatchers resolve the publication destination:

| Variant | Meaning |
| --- | --- |
| `PublicationTarget.ContractDefault` | Transport target derived from the stored contract name and module configuration |
| `PublicationTarget.Topic(name)` | Explicit topic or channel stored with the envelope |
| `PublicationTarget.Exchange(name)` | Explicit AMQP exchange name stored with the envelope |
| `PublicationTarget.Queue(name)` | Explicit AMQP queue name stored with the envelope |

All 3 explicit variants persist to the envelope topic column at enqueue time. Dispatchers resolve the transport destination from that stored hint.

`Exchange` and `Queue` name AMQP concepts. Prefer `Topic` on non-AMQP transports. For broker-specific destination mapping, see the dispatch guides under [Integrations](../integrations/amqp.md).

### Batch Writers

`EnqueueBatchAsync` enqueues heterogeneous events in one store round trip. Build each entry with the untyped `OutboxEnqueueItem`. It carries an explicit runtime type for contract lookup. The method returns receipts in the same order as the input items.

```csharp
IReadOnlyList<OutboxEnqueueItem> items =
[
    OutboxEnqueueItem.From(
        new OrderSubmittedIntegrationEvent { OrderId = orderId },
        typeof(OrderSubmittedIntegrationEvent)),
    OutboxEnqueueItem.From(
        new CustomerNotifiedIntegrationEvent { CustomerId = customerId },
        typeof(CustomerNotifiedIntegrationEvent)),
];

IReadOnlyList<OutboxReceipt> receipts = await outbox.EnqueueBatchAsync(items, cancellationToken).ConfigureAwait(false);
```

`ITransactionalOutbox` and `ITransactionalOutbox<TContext>` expose the same `EnqueueBatchAsync` shape. On those paths, the batch stages inside the caller transaction and commits atomically with it. See [Transactional Messaging Writes](transactional-writes.md).

## Registration (Nested Builder Only)

Register contracts, storage, dispatch, and the processor inside one `AddOutbox` call:

```csharp
services.AddLiteBus(builder =>
{
    builder.AddOutbox(outbox =>
    {
        outbox.Contracts.Register<OrderSubmittedIntegrationEvent>(
            name: "orders.events.order-submitted",
            version: 1);

        outbox.UseProcessorOptions(new OutboxProcessorOptions { BatchSize = 100 });

        outbox.UseInMemoryStorage();
        outbox.UseInProcessDispatch();
        outbox.EnableOutboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
    });
});
```

## Processor Options

`OutboxProcessorOptions` inherits the shared durable settings. The processor reads them at creation.

| Option | Default | Role |
| --- | --- | --- |
| `BatchSize` | `20` | Messages leased per processing pass; must be greater than zero |
| `LeaseDuration` | 1 minute | How long a lease lasts before another worker may reclaim the row |
| `DispatcherConcurrency` | `1` | Parallel dispatch workers per pass; keep `1` when arrival order matters |
| `LeaseHeartbeatInterval` | 15 seconds | Lease renewal cadence during dispatch; zero disables renewal |
| `Retry` | `new RetryOptions()` | Retry policy; see [Retry and Dead Letter](#retry-and-dead-letter) |
| `LeaseOwner` | Generated | Owner on leased rows, defaulting to machine name, process id, and a random suffix |
| `TenantId` | `null` | When set, leases only that tenant partition; `null` leases all tenants |
| `HonorShutdownTokenOnPersist` | `false` | Whether terminal persist observes the shutdown token |
| `HookFailurePolicy` | Dispatcher default | `null` keeps the dispatcher recommendation, and an explicit value overrides it |

`LeaseHeartbeatInterval` must be less than or equal to half of `LeaseDuration`. Processor construction throws `ArgumentOutOfRangeException` otherwise.

Larger batches reduce store round trips but hold more leases during dispatch. Longer leases tolerate slow handlers but delay recovery after a worker crash. Before raising `DispatcherConcurrency`, see [Ordering and Concurrency Guarantees](ordering.md).

## Processor Host Options

`EnableOutboxProcessor` registers the background loop on the generic host. Its options control lifecycle and polling only:

| Option | Default | Role |
| --- | --- | --- |
| `Enabled` | `true` | Whether the processor loop runs |
| `PollInterval` | 1 second | Delay between poll cycles when the previous batch was empty or partial |
| `StartupDelay` | Zero | Delay after host start before the first poll cycle |
| `UseAdaptivePolling` | `true` | Skip the poll delay after a full batch |

```csharp
outbox.EnableOutboxProcessor(host =>
{
    host.StartupDelay = TimeSpan.FromSeconds(10);
    host.UseAdaptivePolling = false;
    host.PollInterval = TimeSpan.FromSeconds(5);
});
```

See [Hosted Services](../architecture/hosted-services.md) for how processor loops bind to the generic host.

## Retention Cleanup

Published rows accumulate until deleted. `EnableCleanup` registers a background loop that deletes published rows older than the retention period:

```csharp
outbox.EnableCleanup(cleanup =>
{
    cleanup.Interval = TimeSpan.FromHours(6);
    cleanup.Retention = TimeSpan.FromDays(7);
});
```

| Option | Default | Role |
| --- | --- | --- |
| `Enabled` | `true` | Whether the cleanup loop runs |
| `Interval` | 1 hour | Delay between cleanup passes; must be greater than zero |
| `Retention` | `null` | How long published rows are kept; `null` disables deletion |

When `Retention` is `null`, the loop exits without deleting rows, so calling `EnableCleanup` without setting `Retention` retains everything.

`IOutboxManager.RunRetentionPurgeAsync` runs the same purge on demand and returns the deleted row count. Unlike the inbox manager, it throws `OutboxManagementException` when retention is unset. `IOutboxManager.GetRetentionStatusAsync` reports the configured policy and the most recent cleanup outcome.

## Processing Versus Publishing

Inbox and outbox use asymmetric naming on purpose. Inbox acceptance (`AcceptAsync`) only stores a command. Processing happens later in `PipelinedInboxProcessor`.

Outbox enqueue (`EnqueueAsync`) only stores an event. When a dispatcher calls `IEventMediator` or an external broker, publication happens later in `PipelinedOutboxProcessor`. For cross-process notifications that must commit with application state, do not call `PublishAsync` directly.

## Dispatch (`Use*` Extensions)

| Extension | Package | Behavior |
| --- | --- | --- |
| `UseInProcessDispatch()` | `LiteBus.Outbox.Dispatch.InProcess` | Deserialize and `IEventMediator.PublishAsync` |
| `UseAmqpDispatch(...)` | `LiteBus.Outbox.Dispatch.Amqp` | Publish through the root AMQP transport with contract headers |
| `UseAzureServiceBusDispatch(...)` | `LiteBus.Outbox.Dispatch.AzureServiceBus` | Publish through the root Azure Service Bus transport |
| `UseAwsSqsDispatch(...)` | `LiteBus.Outbox.Dispatch.AwsSqs` | Publish through the root Amazon SQS transport |
| `UseKafkaDispatch(...)` | `LiteBus.Outbox.Dispatch.Kafka` | Publish through the root Kafka transport |
| `UseInMemoryDispatch(...)` | `LiteBus.Outbox.Dispatch.InMemory` | Publish through in-memory transport (tests, local pipelines) |

Register exactly 1 dispatcher per outbox module.

## Tenant Routing and Contract Resolution

To compute the transport route from tenant metadata before topic and route delegate fallbacks, set an `ITenantRoutingStrategy` on the transport dispatcher options. The strategy is a transport concern. Set it on `TransportOutboxDispatcherOptions` in `LiteBus.Outbox.Dispatch`, not on the outbox builder. The example strategy type is application code that implements the port:

```csharp
public sealed class TenantRouteStrategy : ITenantRoutingStrategy
{
    public string ResolveRoute(string? tenantId, string contractName, string? topic) => topic ?? contractName;
}

outbox.UseAmqpDispatch(options => options.TenantRoutingStrategy = new TenantRouteStrategy());
```

The strategy receives the envelope tenant id, contract name, and topic hint. Its return value becomes the transport publish route. Without a strategy, the dispatcher falls back in order: `ResolveRoute` when set, then the envelope topic when present, then the contract name.

To select the CLR type used for contract lookup during enqueue instead of the runtime instance type, register an `IMessageContractResolver`:

```csharp
outbox.UseContractResolver(new DeclaredTypeMessageContractResolver());
```

When no resolver is registered, writers use the runtime message instance type for contract lookup.

## Storage (`Use*` Extensions)

| Extension | Package |
| --- | --- |
| `UseInMemoryStorage()` | `LiteBus.Outbox.Storage.InMemory` |
| `UsePostgreSqlStorage(...)` | `LiteBus.Outbox.Storage.PostgreSql` |
| `UseEntityFrameworkCoreStorage(...)` | `LiteBus.Outbox.Storage.EntityFrameworkCore` |
| `UseSqliteStorage(...)` | `LiteBus.Outbox.Storage.Sqlite` |

### In-Memory Store

The in-memory store is process-local, for unit tests and local development. It is thread-safe within one process. Before `EnableOutboxProcessor()`, register storage and a dispatcher. When the processor is enabled without a dispatcher, module build fails.

### PostgreSQL Store

```csharp
builder.AddAmqpTransport(new AmqpConnectionOptions
{
    Uri = new Uri(configuration.GetConnectionString("Amqp")!)
});

builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderSubmittedIntegrationEvent>(
        "orders.events.order-submitted",
        version: 1);

    outbox.UsePostgreSqlStorage(pg =>
    {
        pg.UseDataSource(dataSource);
    });

    outbox.UseAmqpDispatch(o => o.DefaultDestination = "orders.events");

    outbox.EnableOutboxProcessor();
});
```

`EnsureSchemaCreationOnStartup` defaults to `true`, so a plain `UsePostgreSqlStorage` call creates the schema at startup. Migration-owned production deployments must set it to `false` via `UseOptions`. Keep `ValidateSchemaCreationOnStartup` (`true`), so startup validates instead of creating. See [PostgreSQL Schema Management](../integrations/postgresql-schema-management.md) for creation and validation.

PostgreSQL outbox schema version **2** stores opaque payload text and includes `lease_generation` and the nullable `handler` target used by per-handler delivery. Version 2 adds the nullable `handler` column to the version 1 shape, and `EnsureAsync` upgrades version 1 tables automatically. The schema manager requires the complete current shape.

When inbox and outbox use one database, pass the same `NpgsqlDataSource` instance to both. See [Transactional Messaging Writes](transactional-writes.md).

### Transactional Writes (Domain + Outbox)

Default `IOutbox.EnqueueAsync` commits immediately through the singleton store. It does not join an open domain transaction.

| Situation | API |
| --- | --- |
| Ingress, tools, fire-and-forget enqueue | `IOutbox` |
| Command handler plus EF `DbContext` | `ITransactionalOutbox<TContext>`: [Outbox EF Core storage](../integrations/outbox-ef-core-storage.md) |
| Command handler plus PostgreSQL (Marten, Dapper, ADO.NET) | `ITransactionalOutbox`: [Transactional Messaging Writes](transactional-writes.md) |

### Domain Event Staging

`StageCollectedEvents` registers the default scoped `IDomainEventCollector` and a completion handler. When a mediation completes successfully, the handler drains the collector into `ITransactionalOutbox`. It runs at `HandlerPriorities.Persistence`, before the application's commit at `HandlerPriorities.UnitOfWork`. The staged rows therefore join the unit of work that produced them.

```csharp
builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderPlacedIntegrationEvent>("orders.events.placed", 1);
    outbox.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
    outbox.StageCollectedEvents();
});

// In the command handler, after the aggregate change:
collector.Collect(new OrderPlacedIntegrationEvent { OrderId = order.Id });
```

Staging runs only on `MediationOutcome.Succeeded`. A failed mediation stages nothing. The staging handler resolves `ITransactionalOutbox` lazily, only when the drain stages at least one message. Mediations that collect nothing therefore never touch it.

The application must register a scoped non-generic `ITransactionalOutbox` (the ambient PostgreSQL provider, the Entity Framework Core interceptor adapter, or the Marten writer). Collecting events without one fails staging with a descriptive error. Entity Framework Core registers the non-generic adapter over `ITransactionalOutbox<TContext>` only when `EnableSaveChangesInterceptor()` is set.

When `UseAmbientTrace` is also enabled, staged envelopes stamp ambient trace. When `UseAmbientTenant` is also enabled, staged envelopes stamp the ambient execution identity tenant. See [Domain Events and Unit of Work](domain-events-and-unit-of-work.md) for the aggregate and transaction-boundary pattern.

### Decide and Translate Before Staging

Between harvest and stage, the staging handler decides what each drained event does and translates it. Each event matches its exact runtime type against the registered per-type decisions. Translated messages are published messages and stage directly without a further decision, so translation cannot loop.

| Decision | Registration | Behavior |
| --- | --- | --- |
| Translate with a function | `TranslateDomainEvent<TEvent>(e => [...])` | Maps one domain event to zero or more messages to stage. An empty list stages nothing. |
| Translate with a translator | `TranslateDomainEvent<TEvent, TTranslator>()` | Resolves `IDomainEventTranslator<TEvent>` from the dispatch scope, so the translator reads scoped services. |
| Stage unchanged | `StageDomainEvent<TEvent>()` | Stages the event as it is, for an event whose domain shape is the published contract. The event needs a contract registration like any staged message. |
| Ignore | `IgnoreDomainEvent<TEvent>()` | Drops the event without staging it. Ignored events need no contract registration. |
| Publish in process | `PublishDomainEventInProcess<TEvent>()` | Publishes the event through `IEventMediator` after the commit, as a root mediation with a cause. |
| Subscribed staging | `StageSubscribedDomainEvents()` | Stages a drained event unchanged when the message registry holds a subscribed main handler for it, directly or through a base type or interface, and no translator is registered for it. |
| Translator scan | `RegisterTranslatorsFromAssembly(assembly)` | Registers every concrete `IDomainEventTranslator<TEvent>` in the assembly, like one explicit translator registration per translator. |
| Undecided policy | `RequireDomainEventDecision()` | Fails staging before the commit when a drained event has no registered decision. |

The outbox composition section lists every decided event type with its decision kind (`Translate`, `Ignore`, `PublishInProcess` or `Stage`) and the undecided policy, so a composition check or a reviewer reads which events leave the process and how.

```csharp
builder.AddOutbox(outbox => outbox
    .StageCollectedEvents()
    .TranslateDomainEvent<WorkspaceErasureRequestedDomainEvent>(
        static e => [WorkspaceErasureRequestedModuleEvent.From(e)])
    .TranslateDomainEvent<DiagnosisRecordedDomainEvent, DiagnosisRecordedTranslator>()
    .IgnoreDomainEvent<ChartOfAccountsChangedDomainEvent>()
    .StageDomainEvent<InvoiceIssuedEvent>()
    .PublishDomainEventInProcess<OrderShippedDomainEvent>()
    .RequireDomainEventDecision());
```

Translation runs inside the staging completion handler, before the unit of work commits and inside the transaction scope. A translator receives a `DomainEventTranslationContext` with the mediated message type, the dispatch-scope provider, and the ambient correlation, causation, and tenant values, so a translator that loads data observes the same uncommitted writes the handlers produced.

A domain event type declares one decision. An identical repeat is a no-op. A different decision for the same event type fails composition with `LiteBusConfigurationException` naming both. Two translation functions are identical only when they are the same delegate instance. A type with no decision follows `UndecidedDomainEventPolicy`: `StageAsIs` stages the event unchanged (the default), `Ignore` drops it, and `Throw` (set by `RequireDomainEventDecision()`) fails staging before the commit. The staging handler throws because harvested types are known only at run time, so a composition check cannot enumerate them.

An event counts as subscribed when the registry holds a main handler for it, directly or through a base type or interface. A projected event counts too, because projection handlers register as event handlers. Pre-stage, post, error, and completion handlers do not subscribe an event. A subscribed event stages unchanged without an explicit `StageDomainEvent<TEvent>()` call once `StageSubscribedDomainEvents()` is set, even under `RequireDomainEventDecision()`; an unsubscribed event still needs `IgnoreDomainEvent<TEvent>()`. At runtime a translator wins over a subscription: when both a translator and a subscription exist for one event, the event translates. Ignoring an event that a handler or projection subscribes to fails composition and names the event, because the ignore and the subscription declare different decisions for the same type. The scan skips abstract classes and open generic definitions because dependency injection cannot construct them, and follows the same conflict rule: an identical repeat is a no-op and a conflicting repeat fails composition naming both decisions.

A decision fault is a configuration fault, never a user refusal. It raises `MessageFaultException` before the commit with a stable code from `DomainEventFaultCodes`, the mediation reports `MediationOutcome.Failed`, and the business write never commits without its declared consequences:

| Code | Meaning |
| --- | --- |
| `domain-events.undecided-event` | A drained event has no registered decision and the undecided policy is `Throw`. |
| `domain-events.translator-missing` | The translator type registered for an event is not registered in dependency injection. |
| `domain-events.invalid-translation` | A translator returned a null list or a list containing a null message. |
| `domain-events.event-mediator-missing` | An event must publish in process but no `IEventMediator` is registered. |
| `domain-events.in-process-publish-unavailable` | An event must publish after the commit but the scoped buffer or the commit listener is not registered. |

An event that publishes in process is recorded during staging and published after the unit of work commits. Each publication runs as a root mediation whose cause has source `MediationCauseSource.DomainEvent`: the cause continues the ambient correlation (starting a new workflow id otherwise) and mints one causation id per recorded event. The mediation runs in the recorded tenant without the causing principal, and the recorded trace metadata is copied into the reaction mediation items. A mediation with no unit of work has no commit to wait for, so its events publish when staging completes instead. There is no pre-commit in-process dispatch: reactions that must join the transaction already exist as post-handlers.

For EF registration, interceptor setup, and duplicate-idempotency behavior on the transactional path, see [Outbox Entity Framework Core Storage](../integrations/outbox-ef-core-storage.md).

## Delivery Semantics

Outbox publication is at-least-once. `PipelinedOutboxProcessor` dispatches through `IOutboxDispatcher` before it persists terminal published state.

A crash or `PersistAsync` failure after a successful broker publish leaves the row leased or pending. The processor then retries, which can duplicate publication downstream. Consumers must deduplicate or handle retries idempotently (for example with `MessageId`, `IdempotencyKey`, or broker deduplication headers).

LiteBus does not implement a two-phase publish acknowledgment in which a broker acknowledgement token is persisted before terminal state. Treat external side effects as idempotent, or wrap dispatch in a custom `IOutboxDispatcher` that records an outbox-side acknowledgement before returning success.

After a crash between broker publish and terminal persist, the processor re-publishes on retry (the `tests/LiteBus.Durable.IntegrationTests/Dispatch/Outbox/InMemory` suite covers this path).

`HonorShutdownTokenOnPersist` on `OutboxProcessorOptions` mirrors the inbox option (default `false` uses `CancellationToken.None` on terminal persist).

## Processing Flow

1. Application code enqueues through `IOutbox.EnqueueAsync` or `ITransactionalOutbox.EnqueueAsync` (when domain and outbox must share one transaction).
2. The writer resolves the contract name and version.
3. The writer serializes and stores an outbox envelope.
4. `PipelinedOutboxProcessor` leases due messages.
5. The processor calls `IOutboxDispatcher.DispatchAsync` for each message.
6. The processor marks the message published, failed for retry, or dead-lettered.

## Store Roles

| Interface | Used by | Responsibility |
| --- | --- | --- |
| `IOutboxStore` | `IOutbox` | Append a pending envelope and return `OutboxAppendResult` with the insertion outcome |
| `IOutboxLeaseStore` | `IOutboxProcessor` | Atomically claim due messages |
| `IOutboxStateWriter` | `IOutboxProcessor` | Persist published, failed, or dead-lettered envelopes |
| `IOutboxDeadLetterStore` | Operator tooling | Requeue dead-lettered messages |
| `IOutboxRetentionStore` | Cleanup services | Delete published messages past retention |
| `IOutboxDiagnosticsStore` | Operators | Report status counts |

## In-Process Dispatch

`UseInProcessDispatch` replays stored events into the local event pipeline instead of a broker.

```csharp
outbox.UseInProcessDispatch();
```

Each dispatch runs as a root mediation inside `RootMediationScope`, with `EventMediationSettings.Cause` set from the envelope correlation and causation ids (`MediationCauseSource.Outbox`). An id the envelope does not carry falls back to the envelope id, so a dispatched reaction always carries a cause. The reaction runs in the envelope tenant restored without the calling principal, its `Parent` is `null`, and nesting rules never evaluate. The immediate path delivers through this same dispatcher, so it observes the same lineage as the processor path. See [Execution Context](../concepts/execution-context.md).

A dispatched message with no registered handler fails the attempt by default. The attempt then retries and eventually dead-letters, rather than being marked `Published`. An immediate `PublishAsync` treats 0 subscribers as a silent no-op, which is defensible when the caller can see there are none. A durable dispatch has no such caller, so the two axes deliberately disagree.

When no handler is registered, the default fails the attempt. A durable dispatch with no subscriber would otherwise mark the row `Published` without effect. After `AllowEnvelopesWithoutHandler(reason)`, if the assembly holding the handlers is never scanned by `AddEvents`, every outbox message is leased, dispatched, and marked `Published` without leaving the process. The backlog reads 0 throughout.

```csharp
// Only when publishing to zero handlers is a state the application deliberately allows.
outbox.UseInProcessDispatch(dispatch =>
    dispatch.AllowEnvelopesWithoutHandler("Audit-only events have no subscriber in this service."));
```

| Option | Default | Behavior |
| --- | --- | --- |
| `RequireHandler` | `true` | A message with no handler fails the dispatch attempt, retries, and dead-letters |
| `RequireHandler` | `false`, set by `AllowEnvelopesWithoutHandler(reason)` | A message with no handler completes and is marked `Published`; the reason is logged as a warning at startup and listed in the composition summary |

### Reaction retries on storage conflicts

When a reaction fails with a storage conflict (an optimistic-concurrency fault, a deadlock, a serialization failure, or a lock wait), the dispatcher publishes the reaction again inside the same dispatch instead of waiting for the next lease. The default retries up to 3 attempts per delivery with an exponential delay from 100 milliseconds, capped at 5 seconds with jitter. Both delivery paths run the same loop: the processor pass and immediate dispatch after the commit.

```csharp
outbox.UseReactionRetry(options =>
{
    options.MaxAttempts = 5;
    options.InitialDelay = TimeSpan.FromMilliseconds(200);
});
```

| Option | Default | Role |
| --- | --- | --- |
| `Enabled` | `true` | `false` keeps conflicts on the ordinary envelope retry schedule |
| `MaxAttempts` | `3` | In-dispatch attempts per delivery, including the first; enforced for every policy |
| `InitialDelay` | 100 ms | Delay before the first in-dispatch retry; doubles per attempt |
| `MaxDelay` | 5 seconds | Cap on the calculated delay |
| `UseJitter` | `true` | Applies a random +-20% factor to the calculated delay |

The retry only answers a classified conflict. A business refusal dead-letters on the first attempt as before, and a configuration fault (`MessageFaultException`) follows the ordinary envelope schedule. A conflict that a refusal classifier translated into a typed refusal still retries: the refusal keeps the storage fault as its cause, and the dispatcher reads through it. Each attempt publishes as a new root mediation with the same cause.

When the bound or the delay must vary per evaluation (per tenant, per contract, per time of day), implement `IOutboxReactionRetryPolicy` and register it with `UseReactionRetryPolicy<TPolicy>()` or `UseReactionRetryPolicyInstance(policy)`. The policy decides per failure with the failure, the in-dispatch attempt number, the message evaluation context, and the dispatch context. Whatever it decides, `MaxAttempts` still bounds the delivery.

Every dispatch stamps an `OutboxDispatchContext` into the mediation items: the envelope id and contract, the store attempt number, the cause, the identity the reaction runs as, and whether the delivery is immediate or background. Handlers read it without ambient state:

```csharp
if (OutboxDispatchContext.TryGet(AmbientExecutionContext.Current.Items, out var dispatch))
{
    // dispatch.Kind is Immediate right after the commit, Background from the processor pass.
}
```

Two counters report the loop: `litebus.outbox.reaction_retry.retries` counts each scheduled in-dispatch retry, and `litebus.outbox.reaction_retry.exhausted` counts each dispatch where a conflict met no further in-dispatch retry. The `outbox-reaction-retry` composition section names the effective policy, whether it is the default, and the bound and curve.

### Per-Handler Delivery

`EnablePerHandlerDelivery` writes 1 envelope per subscribed main handler of each enqueued event, instead of 1 envelope per event. Each reaction then gets its own retry, dead letter, and replay. While the healthy reactions publish, a failing reaction retries alone.

```csharp
builder.AddOutbox(outbox =>
{
    outbox.UseInMemoryStorage();
    outbox.UseInProcessDispatch();
    outbox.EnablePerHandlerDelivery();
});
```

Each envelope records the subscriber name of the handler it is addressed to in the `Handler` column, where `null` means broadcast. A main handler carrying `[SubscriberName("...")]` is recorded under that name; a handler registered with an explicit name, such as a projection adapter registered under its projection's name, is recorded under that name; any other handler is recorded under its full type name. Dispatch publishes each envelope to the main handler whose descriptor subscriber name or full type name equals the recorded value, so an envelope written before the attribute was added still reaches the handler. Pipeline observers (pre-stage, post, error, and completion stages) still run on every targeted dispatch.

A subscriber name survives handler renames. Renaming a handler class or moving its namespace changes its full type name, so envelopes already written for the old name match no handler. When adopting subscriber names on existing handlers, add the attribute first, deploy, let the old envelopes drain, and only then rename the class.

#### Choosing subscriber names

The module that owns a handler owns its subscriber names. The event segment comes from the contract the handler reacts to, so the name stays readable in operations tooling beside the stored contract name.

Name each reaction `<module>.<event>.<reaction>`, with kebab-case segments that match the contract name prefix:

```csharp
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;

[SubscriberName("ledger.entry-posted.cash-projection")]
public sealed class UpdateCashProjectionOnEntryPosted : IEventHandler<EntryPostedEvent>
{
    // ...
}
```

The name states the module, the event, and the reaction. `ledger.entry-posted.cash-projection` reads beside the contract `ledger.events.entry-posted` and says which fact caused which update. `cash.projection` omits the event, so two reactions that update the same projection from different events collide. `UpdateCashProjection` is the class name, so it reintroduces the rename coupling the attribute exists to remove.

A name must be non-empty, at most 200 characters, and use only letters, digits, `.`, `-`, and `_`. Composition refuses two main handlers of one event that share a name, or a name equal to another handler's full type name. `LB1027` reports one subscriber name used by handlers of different message types, because that reuse makes outbox rows hard to read and makes renaming one handler change the other's recorded identity.

#### Retiring a subscriber name

Retire a name in four steps: add the new name, deploy, let the old envelopes drain, then remove the old handler:

1. Add a handler carrying the new name alongside the old one.
2. Deploy both, so new enqueues fan out to the new name while the processor still leases rows addressed to the old one.
3. Let the old envelopes drain until no row carries the old value in the `Handler` column.
4. Remove the old handler and its name.

Do not rename the class and the subscriber name in one deployment. Dispatch matches an envelope to a handler by its subscriber name or its full type name, so an envelope written before the change still reaches the handler only when one spelling survives the deployment. A handler removed before its envelopes drain leaves rows with no matching subscriber, and `RequireHandler` decides those rows as described above.

Enqueueing an event with no subscribed main handler throws `NoHandlerFoundException`. This matches the default `RequireHandler` rule.

The envelope factory derives a caller idempotency key per handler as `{key}:{subscriber-name}`. From a caller-supplied message identifier, it derives deterministic per-handler identifiers from the supplied value and the subscriber name. A retried enqueue therefore resolves to the same rows.

The whole fan-out of one enqueue persists in one batch call, so a mid-fan-out failure never leaves a partial set behind. The returned receipt describes the first per-handler envelope in subscriber-name order. Batch receipts flatten 1 per envelope in item order.

The trade-off is storage. Per-handler delivery writes 1 row per handler instead of 1 row per event.

A handler added after enqueue does not receive already-enqueued events. A handler removed before dispatch leaves its envelopes with no matching subscriber. `RequireHandler` then decides those envelopes.

Use per-handler delivery only with in-process dispatch. Broker dispatchers publish the full event per envelope, so per-handler envelopes would duplicate broker publication. When per-handler delivery meets a transport dispatcher, composition throws `DurableStorageConfigurationException`, unless `AllowPerHandlerDeliveryWithTransportDispatch` acknowledges the duplication.

## Retry and Dead Letter

```csharp
outbox.UseProcessorOptions(new OutboxProcessorOptions
{
    BatchSize = 100,
    LeaseDuration = TimeSpan.FromMinutes(2),
    Retry = new RetryOptions
    {
        MaxAttempts = 12,
        InitialDelay = TimeSpan.FromSeconds(10),
        MaxDelay = TimeSpan.FromMinutes(10),
        Backoff = RetryBackoff.Exponential,
        UseJitter = true
    }
});
```

When no retry policy is set, `RetryOptions` defaults apply:

| Option | Default | Role |
| --- | --- | --- |
| `MaxAttempts` | `5` | Dispatch attempts before the row moves to `DeadLettered`; must be greater than zero |
| `InitialDelay` | 5 seconds | Delay before the first retry |
| `MaxDelay` | 5 minutes | Cap on the calculated delay for `Fixed` and `Exponential` backoff |
| `Backoff` | `Exponential` | `Fixed`, `Exponential`, or `Schedule` |
| `UseJitter` | `true` | Applies a random +-20% factor to the calculated delay |

With the defaults, the 4 retry delays before jitter are 5, 10, 20, and 40 seconds. Each step doubles `InitialDelay`. The 5 minute cap never binds.

Jitter multiplies each delay by a factor between 0.8 and 1.2. The result stays bounded by `MaxDelay`.

`Retry.MaxAttempts` counts dispatch attempts recorded on the leased envelope. Requeue operations through `IOutboxManager.RequeueAsync` return `RequeueResult { Requested, Requeued }`.

### Explicit Retry Schedules

`RetryBackoff.Fixed` and `RetryBackoff.Exponential` derive every delay from `InitialDelay` under the `MaxDelay` cap. That derivation cannot express a window that starts inside a minute and still reaches days. Exponential from 1 minute reaches roughly 4 hours by the 9th attempt. Stretching the tail to a week also pushes the first few retries hours apart.

`RetryBackoff.Schedule` takes the ladder directly:

```csharp
Retry = new RetryOptions
{
    MaxAttempts = 8,
    Backoff = RetryBackoff.Schedule,
    Delays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(8),
        TimeSpan.FromDays(1),
        TimeSpan.FromDays(3),
        TimeSpan.FromDays(7)
    ]
}
```

| Rule | Behavior |
| --- | --- |
| Attempt past the end of the ladder | Repeats the last entry rather than failing or wrapping |
| `MaxDelay` | Does not clamp ladder entries, because the ladder is the policy |
| `UseJitter` | Still applies, bounded by the ladder entry rather than by `MaxDelay` |
| Empty `Delays` with `Backoff = Schedule` | Refused at composition, not at the first failure |
| `Delays` with any other backoff | Ignored |

The module validates `Delays` at build. A misconfigured ladder fails at boot rather than on the first failure.

After-dispatch hook failures follow `HookFailurePolicy` on `OutboxProcessorOptions`. The property defaults to `null`, which keeps the dispatcher recommendation. Set an explicit value to override it.

Registration order does not matter. A batch-only `UseProcessorOptions` call keeps the transport default.

| Dispatcher | Default `HookFailurePolicy` | Behavior after successful publish |
| --- | --- | --- |
| Transport (`UseAmqpDispatch`, `UseInMemoryDispatch`, and siblings) | `CompleteDespiteHookFailure` | Logs the hook error and persists published state without re-publishing |
| In-process (`UseInProcessDispatch`) | `DeadLetter` | Moves the row to dead letter without re-publishing |

When hook side effects must block terminal completion, set `HookFailurePolicy = ProcessorHookFailurePolicy.DeadLetter` on transport dispatchers. Overriding the transport default dead-letters a message the broker already accepted. The processor re-leases it after replay and publishes it a second time.

When hook persistence should not undo a successful handler publication, set `HookFailurePolicy = ProcessorHookFailurePolicy.CompleteDespiteHookFailure` on in-process dispatch.

Transport dispatchers (`UseAmqpDispatch`, `UseAwsSqsDispatch`, and siblings) accept `ValidatePayloadBeforeDispatch` on their options. When `false` (default), invalid JSON is not deserialized before publish. When `true`, deserialization runs before the transport call, so corrupt payloads fail fast without broker side effects.

Batch enqueue expands items through `IOutboxEnvelopeFactory.CreateManyAsync` in parallel and persists the flattened envelopes in one batch.

## Next

- Registration to processed message: [Durable Messaging Walkthrough](walkthrough.md)
- Atomic domain plus outbox: [Transactional messaging writes](transactional-writes.md)
- Domain events: [Domain events and unit of work](domain-events-and-unit-of-work.md)
- Read models: [Projections](projections.md)
- Custom storage: [Custom stores and dispatchers](../extending/custom-stores-and-dispatchers.md)
