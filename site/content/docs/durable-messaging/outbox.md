# Transactional Outbox

The transactional outbox stores an event with its state change so publication happens only after the change commits. This page covers enqueue metadata, per-handler delivery, immediate dispatch after the commit, processor retries, and cleanup for published rows.

Prerequisites: [Durable Messaging](README.md) for delivery semantics, and [Transactional Writes](transactional-writes.md) for writer choice inside a domain transaction.

## Why and When to Use

A place-order handler saves the order and then publishes `OrderSubmitted` for fulfillment and notification handlers. Publish before the save commits and a rollback announces an order that never persisted. Publish after the save in a separate call and a crash between the two calls loses the event while the order survives. The outbox prevents both outcomes by storing the event row in the same transaction as the order: a rollback writes neither row, and a commit keeps the event durably stored for later publication.

Use the outbox when publication must commit with a state change, when an event must survive a crash between the state change and publication, or when operators need stored rows to inspect publication failures and replay them. Do not publish through the outbox when a reaction must take effect before the commanding caller returns and no retry fallback is acceptable; publish in process for that case, or mark the reaction for immediate dispatch and accept the processor fallback on failure. Do not expect exactly-once publication from the outbox, because delivery is at-least-once and consumers must deduplicate repeated delivery.

## Register the Outbox

Register contracts, storage, dispatch, and the processor loop inside one `AddOutbox` call:

```csharp
builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderSubmitted>(
        name: "orders.events.order-submitted",
        version: 1);
    outbox.Contracts.Register<CustomerNotified>(
        name: "orders.events.customer-notified",
        version: 1);

    outbox.UseInMemoryStorage();
    outbox.UseInProcessDispatch();
    outbox.EnableOutboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
});
```

| Registration | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Contract per stored type | Required | Enqueue cannot resolve contract name and version |
| Storage (`Use*Storage`) | Required | Composition fails with no outbox store |
| Dispatcher (`Use*Dispatch`) | Required with the processor | Processor enablement fails at build; LB1014 reports it |
| Processor loop (`EnableOutboxProcessor`) | Optional | Rows store but nothing publishes until a pass runs |

Declare `[MessageContract(name, version)]` on the event type and scan its assembly with `RegisterFromAssembly`, or register explicitly with `Contracts.Register<TEvent>(name, version)` as in the sample. When both supply a contract, the name and version must match. Analyzer LB1017 reports an attributed durable type that lacks explicit registration, and LB1007 reports a handled durable type with neither an attribute nor a registration. See [Roslyn Analyzers](../reference/analyzers.md).

Storage adapters register through `UseInMemoryStorage`, `UsePostgreSqlStorage`, `UseEntityFrameworkCoreStorage`, and `UseSqliteStorage`, with in-memory storage for tests and single-process runs. PostgreSQL outbox tables use schema version 2, which adds the nullable `handler` column for per-handler delivery. See [Storage Adapters](../integrations/storage/README.md) for adapter packages.

## Enqueue Events with Metadata

`IOutbox.EnqueueAsync` stores an event and returns a receipt. Publication happens later in the outbox processor, so the receipt confirms storage rather than broker delivery. Build each enqueue with `OutboxEnqueueItem<TEvent>` and compose the per-event concerns on `OutboxEnqueueMetadata`:

```csharp
public sealed record OrderSubmitted
{
    public required Guid OrderId { get; init; }
}

Guid orderId = Guid.NewGuid();
Guid messageId = Guid.NewGuid();
string correlationId = "checkout-42";

var receipt = await outbox.EnqueueAsync(
    OutboxEnqueueItem<OrderSubmitted>.From(
        new OrderSubmitted { OrderId = orderId },
        OutboxEnqueueMetadata.Immediate with
        {
            Identity = new MessageIdentity.Supplied(messageId),
            Target = new PublicationTarget.Topic("orders"),
            Trace = new MessageTrace.Correlated(correlationId),
        }),
    cancellationToken).ConfigureAwait(false);
```

| Concern | Variants | Effect |
| --- | --- | --- |
| Identity | `Generated` or `Supplied(id)` | Store-generated id or a caller-owned message id |
| Idempotency | `None` or `Keyed(key)` | Tenant-scoped insert-time deduplication on the key |
| Visibility | `Immediate`, `At(time)`, `After(delay)` | Earliest time the processor may lease the row |
| Trace | `None`, `Correlated(id)`, `Workflow`, `Distributed` | Correlation, causation, and distributed context on the envelope |
| Tenancy | `Unscoped` or `Isolated(tenantId)` | Tenant partition stored on the row |
| Target | `ContractDefault`, `Topic(name)`, `Exchange(name)`, `Queue(name)` | Publication destination hint stored with the row |

When the store inserts a row, `receipt.Outcome` is `Enqueued`. When a duplicate message id or tenant-scoped idempotency key resolves to an existing row, the outcome is `AlreadyEnqueued`. Under strict idempotency conflict handling, an identical replay returns the existing row, and only a conflicting submission that differs in id, contract, payload, topic, handler, keys, correlation, causation, or tenant throws `IdempotencyConflictException`.

Start from `OutboxEnqueueMetadata.Immediate` and change one concern at a time with `with`, or use a static factory on `OutboxEnqueueItem<TEvent>`:

| Factory | Sets |
| --- | --- |
| `From(message)` | Default metadata |
| `From(message, metadata)` | Caller-supplied metadata |
| `ScheduledAt(message, visibleAfter)` | Visibility at an absolute UTC time |
| `ScheduledAfter(message, delay)` | Visibility after a relative delay |
| `WithIdempotency(message, key)` | Keyed idempotency for insert-time deduplication |
| `WithIdentity(message, messageId)` | Caller-supplied message id |
| `WithTopic(message, topic)` | Explicit publication topic stored with the row |
| `FromAmbient(message)` | Trace stamped from the ambient execution context |

`PublicationTarget.ContractDefault` derives the destination from the contract name and module configuration. The three explicit variants persist to the envelope topic column at enqueue time, and dispatchers resolve the transport destination from that stored hint. `Exchange` and `Queue` name AMQP concepts, so prefer `Topic` on other transports.

### Propagate trace and tenant from the ambient context

`FromAmbient` stamps trace metadata from the ambient execution context onto the item. For a handler of an inbox-dispatched command, the causation id becomes the incoming inbox message id, the correlation id carries over, and a missing correlation id falls back to the incoming message id. For a handler of an outbox-dispatched event, no incoming message id is stored, so the ambient causation id is preserved without an envelope-id fallback. An ambient distributed trace context is preserved in both cases, and outside a mediation the item matches `From(message)` with `Trace` set to `MessageTrace.None`. Only trace metadata propagates; tenant, visibility, and identity keep their item values. A `MessageTrace.Distributed` context must be a valid JSON object text, and creation throws `ArgumentException` for other text on every provider.

Two module options apply the same propagation without per-item factories. `UseAmbientTrace()` fills ambient trace onto every enqueue whose item trace is `None`, and `UseAmbientTenant()` stamps the ambient execution identity tenant onto every envelope that carries `TenantScope.Unscoped`. An explicit item value always wins over the ambient value in both options.

## Enqueue a Batch

`EnqueueBatchAsync` stores heterogeneous events in one store round trip. Build each entry with the untyped `OutboxEnqueueItem`, which carries an explicit runtime type for contract lookup, and read the receipts back in input order:

```csharp
public sealed record CustomerNotified(Guid CustomerId);

IReadOnlyList<OutboxEnqueueItem> items =
[
    OutboxEnqueueItem.From(
        new OrderSubmitted { OrderId = orderId },
        typeof(OrderSubmitted)),
    OutboxEnqueueItem.From(
        new CustomerNotified(customerId),
        typeof(CustomerNotified)),
];

IReadOnlyList<OutboxReceipt> receipts = await outbox.EnqueueBatchAsync(items, cancellationToken).ConfigureAwait(false);
```

With per-handler delivery enabled, batch receipts flatten to one receipt per envelope in item order, then handler-name order within each item. Transactional outbox writers expose the same batch shape inside the caller transaction.

## Enqueue Inside the Domain Transaction

Plain `IOutbox.EnqueueAsync` commits at once through the singleton store and does not join an open domain transaction. Use a transactional writer when the event row must commit with domain rows:

| Situation | Writer |
| --- | --- |
| Edge enqueue, tools, ingress-style writes | `IOutbox` |
| Handler plus EF Core `DbContext` | `ITransactionalOutbox<TContext>` |
| Handler plus PostgreSQL with Marten, Dapper, or ADO.NET | `ITransactionalOutbox` |

Inside a command handler, inject the transactional writer for your context and enqueue beside the domain writes. A rollback discards the staged row with the domain change, and a duplicate message id or tenant-scoped idempotency key on the EF Core path fails `SaveChanges` for the whole unit of work instead of returning an existing row. See [Transactional Writes](transactional-writes.md) for registration, enlistment, and duplicate behavior per store.

Domain events collected on an aggregate stage through the same transactional path. Call `StageCollectedEvents()` on the outbox builder, collect events with `IDomainEventCollector.Collect` inside the handler, and the staging completion handler drains the collector into `ITransactionalOutbox` at persistence priority, before your unit of work commits. Staging runs only after a succeeded mediation, and a succeeded mediation that collects nothing never resolves the transactional writer. Decide per event type whether harvested events stage unchanged, translate, publish in process, or drop; see [Unit of Work and Domain Events](../mediation/unit-of-work-and-domain-events.md).

## Lease and Publish with the Processor

The writer resolves the contract from the event runtime type, serializes the event, and stores an `OutboxEnvelope`. `IOutboxProcessor` leases due envelopes in batches, dispatches each one through `IOutboxDispatcher`, and persists the published, failed, or dead-lettered state. Each lease records `LeaseOwner` and `LeaseGeneration` on the row, heartbeat renewal extends the lease during a slow dispatch, and terminal persist matches on owner and generation so a stale worker cannot overwrite a newer attempt.

`OutboxProcessorOptions` carries the shared durable settings, and the processor reads them at creation:

| Option | Default | Role |
| --- | --- | --- |
| `BatchSize` | `20` | Rows leased per pass; must be greater than zero |
| `LeaseDuration` | 1 minute | Lease length before another worker may reclaim the row |
| `DispatcherConcurrency` | `1` | Parallel dispatch workers per pass |
| `LeaseHeartbeatInterval` | 15 seconds | Lease renewal cadence; zero disables renewal |
| `Retry` | `new RetryOptions()` | Retry policy for failed dispatch |
| `LeaseOwner` | Generated | Owner name written on leased rows |
| `TenantId` | `null` | Tenant partition to lease; `null` leases all tenants |
| `HonorShutdownTokenOnPersist` | `false` | Whether terminal persist observes the shutdown token |
| `HookFailurePolicy` | `null` | Dispatcher recommendation unless you set a value |

`LeaseHeartbeatInterval` must be at most half of `LeaseDuration`, and processor construction throws `ArgumentOutOfRangeException` otherwise. With `HookFailurePolicy` unset, transport dispatchers complete despite an after-dispatch hook failure so a broker-accepted message is not published a second time, and in-process dispatch dead-letters on hook failure. An explicit value overrides the dispatcher recommendation on either dispatcher. `HonorShutdownTokenOnPersist` defaults to `false`, so terminal persist runs with `CancellationToken.None` and completes during shutdown at lower duplicate risk; see [Durable Messaging](README.md) for the shutdown trade-off on both axes.

`EnableOutboxProcessor` registers the background loop on the generic host with host options for `Enabled` (`true`), `PollInterval` (1 second), `StartupDelay` (zero), and `UseAdaptivePolling` (`true`, skip the poll delay after a full batch).

Publication is at-least-once. The processor dispatches through `IOutboxDispatcher` before it persists terminal published state, so a crash or a failed persist after a successful broker publish duplicates the publication on retry. Consumers deduplicate on message id, idempotency key, or broker deduplication headers, and wrap side effects in idempotent handlers. LiteBus persists no broker acknowledgement token before terminal state, so treat the broker publish as repeatable.

## Choose a Dispatcher

Register exactly one dispatcher per outbox module:

| Extension | Behavior |
| --- | --- |
| `UseInProcessDispatch()` | Deserialize and publish through `IEventMediator` in this process |
| `UseAmqpDispatch(...)` | Publish through the root AMQP transport with contract headers |
| `UseAzureServiceBusDispatch(...)` | Publish through the root Azure Service Bus transport |
| `UseAwsSqsDispatch(...)` | Publish through the root Amazon SQS transport |
| `UseKafkaDispatch(...)` | Publish through the root Kafka transport |
| `UseInMemoryDispatch(...)` | Publish through the in-memory transport for tests and local pipelines |

In-process dispatch runs each reaction as a root mediation inside `RootMediationScope`, with the cause set from the envelope correlation and causation identifiers and the envelope id as fallback. The reaction runs in the envelope tenant restored without the calling principal, its `Parent` is `null`, and nesting rules never evaluate. Immediate dispatch delivers through the same dispatcher, so both paths observe the same lineage.

A dispatched event with no registered handler fails the attempt by default. The attempt retries and eventually dead-letters instead of marking the row `Published` without effect, because a durable dispatch has no caller to observe the missing handler. Call `AllowEnvelopesWithoutHandler(reason)` on the in-process dispatch options only when publishing to zero handlers is a deliberate state for the service; the reason logs as a warning at startup and appears in the composition summary. An immediate `IEventMediator.PublishAsync` call with zero subscribers stays a silent no-op, so durable dispatch and immediate mediation deliberately differ on this case.

When a reaction fails with a classified storage conflict, such as an optimistic-concurrency fault or a deadlock, the in-process dispatcher republishes the reaction inside the same dispatch instead of waiting for the next lease. `UseReactionRetry` defaults to 3 attempts from 100 milliseconds, doubling to a 5-second cap with jitter, and `MaxAttempts` bounds the delivery even when a custom `IOutboxReactionRetryPolicy` registered through `UseReactionRetryPolicy<TPolicy>()` decides later retries. A business refusal still dead-letters on the first attempt, and a configuration fault follows the ordinary envelope retry schedule.

## Deliver Each Reaction Separately

`EnablePerHandlerDelivery()` writes one envelope per subscribed main handler of each event instead of one envelope per event. Each reaction then retries, dead-letters, and replays on its own row while the healthy reactions publish:

```csharp
builder.AddOutbox(outbox =>
{
    outbox.UseInMemoryStorage();
    outbox.UseInProcessDispatch();
    outbox.EnablePerHandlerDelivery();
});
```

Each envelope records the addressed handler in the `Handler` column, where `null` means broadcast to every subscriber. Dispatch publishes each envelope to the main handler whose subscriber name or full type name equals the recorded value, and pipeline observers still run on every targeted dispatch. The envelope factory derives a per-handler idempotency key as `{key}:{subscriber-name}` from a caller key and deterministic per-handler message ids from a caller-supplied id, so a retried enqueue resolves to the same rows. The whole fan-out persists in one batch call, the returned receipt describes the first envelope in subscriber-name order, and enqueueing an event with no subscribed main handler throws `NoHandlerFoundException`.

### Name subscribers with `SubscriberName`

Without an attribute, the recorded name is the handler full type name, so renaming the class or moving its namespace strands envelopes already written. Give each handler a stable subscriber name in the form `<module>.<event>.<reaction>` with kebab-case segments that match the contract name prefix:

```csharp
[SubscriberName("orders.order-submitted.inventory-projection")]
public sealed class UpdateInventoryOnOrderSubmitted : IEventHandler<OrderSubmitted>
{
    private readonly IInventoryProjectionStore _inventory;

    public UpdateInventoryOnOrderSubmitted(IInventoryProjectionStore inventory) => _inventory = inventory;

    public async Task HandleAsync(OrderSubmitted message, CancellationToken cancellationToken = default)
    {
        await _inventory.ApplyOrderSubmittedAsync(message.OrderId, cancellationToken).ConfigureAwait(false);
    }
}
```

A name must be non-empty, at most 200 characters, and contain only letters, digits, `.`, `-`, and `_`. Composition refuses two main handlers of one event that share a name, or a name equal to another handler full type name. Analyzer LB1027 reports one subscriber name shared by handlers of different message types, because reuse makes outbox rows hard to read in operations tooling and makes a rename of one handler change the recorded identity of another.

Duplicate handler simple names across assemblies need a runtime check in addition to compile-time analysis. LB1012 compares handler simple names across assemblies at build time, but sibling module assemblies that do not reference each other and reference assemblies that strip non-public types hide some collisions from the analyzer. Composition records every cross-assembly simple-name collision for one message without an explicit `[SubscriberName]` in `LiteBusCompositionSummary.CrossAssemblyHandlerNameCollisions`, and per-handler delivery fails startup on the collision when `EnablePerHandlerDelivery()` is active. Rename one handler, remove the stale duplicate, or disambiguate with `[SubscriberName]`. `EventModuleBuilder.RequireDistinctHandlerSimpleNames()` opts plain event handlers into the same startup failure without per-handler delivery.

A handler added after enqueue never receives events already enqueued, because its envelope was never written. A handler removed before dispatch leaves envelopes with no matching subscriber, and `RequireHandler` decides those rows as described for dispatch without a handler. Retire a subscriber name in four steps:

1. Add a handler carrying the new subscriber name alongside the old handler.
2. Deploy both handlers, so new enqueues fan out to the new name while the processor still leases rows addressed to the old name.
3. Let the old envelopes drain until no row carries the old value in the `Handler` column.
4. Remove the old handler and its subscriber name.

Run the rename of a handler class and the change of its subscriber name in separate deployments. Dispatch matches an envelope by subscriber name or full type name, so an envelope written before either change still reaches the handler when one spelling survives the deployment. The trade-off is storage: per-handler delivery writes one row per handler instead of one row per event.

Use per-handler delivery with in-process dispatch. Broker dispatchers publish the full event once per envelope, so per-handler envelopes would duplicate broker publication. Composition throws `DurableStorageConfigurationException` when per-handler delivery meets a transport dispatcher, unless `AllowPerHandlerDeliveryWithTransportDispatch()` acknowledges the duplicate broker publication.

## Dispatch Immediately After the Commit

A projection handler that refreshes a read model faces a timing conflict. The background processor publishes the staged envelope seconds after the command commits, so the next request can read a stale projection after `SendAsync` returns. Publishing the event in process after the commit and letting the outbox publish the stored envelope again runs every handler twice on the healthy path. Immediate dispatch replaces the two publications with one path: after the unit of work commits, LiteBus dispatches the staged envelopes in process through the same envelope handling the processor uses, a success marks the envelope published so the processor never runs the handler again, and a failure leaves the envelope to the normal processor retry.

Mark the handler whose effect must be visible at once with `[DispatchImmediately]`, enable per-handler delivery so the handler gets its own envelope, and enable immediate dispatch on the outbox builder:

```csharp
[DispatchImmediately]
public sealed class OrderProjectionHandler : IEventHandler<OrderSubmitted>
{
    private readonly IOrderProjectionStore _projections;

    public OrderProjectionHandler(IOrderProjectionStore projections) => _projections = projections;

    public async Task HandleAsync(OrderSubmitted message, CancellationToken cancellationToken = default)
    {
        await _projections.UpsertAsync(message.OrderId, cancellationToken).ConfigureAwait(false);
    }
}

builder.AddOutbox(outbox =>
{
    outbox.UseInMemoryStorage();
    outbox.UseInProcessDispatch();
    outbox.EnablePerHandlerDelivery();
    outbox.EnableImmediateDispatch(dispatch =>
    {
        dispatch.Timeout = TimeSpan.FromSeconds(10);
        dispatch.FallbackDelay = TimeSpan.FromSeconds(30);
        dispatch.Mode = OutboxImmediateDispatchMode.Await;
    });
});
```

Stage the event through `ITransactionalOutbox` inside the command handler so the envelope joins the unit of work that produced the order change. Domain events drained through `StageCollectedEvents` participate the same way, because staging runs through the transactional writer. `EnableImmediateDispatch` requires a registered `IUnitOfWork`, an `IOutboxDispatcher`, and a store that implements `IOutboxTargetedLeaseStore`; the shipped PostgreSQL, SQLite, EF Core, and in-memory stores implement that store role. Composition throws `LiteBusConfigurationException` when any requirement is missing, and `FallbackDelay` must be greater than `Timeout`. With per-handler delivery off, a handler class that carries `[DispatchImmediately]` fails composition instead of being ignored, so move the attribute to the event type for event-level immediacy or call `EnablePerHandlerDelivery()`. A transport dispatcher additionally requires `AllowPerHandlerDeliveryWithTransportDispatch()`, because per-handler delivery writes one envelope per handler and a transport dispatcher publishes the full event once per envelope after the commit.

With per-handler delivery, an envelope is immediate when its target handler carries `[DispatchImmediately]`. Without per-handler delivery there is one envelope per event, and the envelope is immediate when the event type carries the attribute. The attribute is class-level and not inherited. Envelopes with scheduled visibility are never immediate. Envelopes staged through the plain `IOutbox` writer are never dispatched immediately, because that writer commits without a unit of work and raises no commit notification; the processor delivers those rows on the normal schedule after the fallback visibility passes.

`OutboxImmediateDispatchMode` decides whether the caller waits for the dispatch:

| Mode | Behavior | Use when |
| --- | --- | --- |
| `Await` (default) | `SendAsync` returns after dispatch or after `Timeout` expires | The next request must read what the handler wrote |
| `Background` | Dispatch runs on a background task with its own scope after the commit | The caller must return fast and handlers should still run ahead of the processor poll |

In `Await` mode the caller cancellation token is not used after the commit, and `Timeout` bounds the wait. In both modes the command outcome never changes because of immediate dispatch, because the domain data already committed before dispatch starts.

One commit with the default `Timeout` of 10 seconds and `FallbackDelay` of 30 seconds behaves as follows:

1. During mediation, each transactional enqueue of an immediate envelope writes `VisibleAfter` as now plus `FallbackDelay`, so the background processor cannot lease the row during that window.
2. The unit of work commits, and the command data is durable from that point.
3. After the commit, unit-of-work completion listeners run in registration order outside a command batch, and once after the single commit inside a batch. A listener that throws is logged and does not fail the mediation.
4. The immediate dispatch listener leases the staged identifiers by id regardless of `VisibleAfter` and passes each envelope through the same handling the processor uses, so success, failure, retry scheduling, dead-lettering, and telemetry follow the processor rules.
5. Each successful envelope is marked published and the processor never runs the handler again, so each healthy handler runs once.
6. Each failed envelope persists with the processor retry visibility instead of waiting out the rest of `FallbackDelay`, and the processor retries the row while the command stays succeeded.
7. When `Timeout` expires, dispatch stops and every leased envelope that dispatch did not reach releases as pending with `VisibleAfter` set to now, so the processor takes the row at once.
8. When the process stops before dispatching, the staged envelopes become visible after `FallbackDelay` and the processor delivers them with no operator action.

Each immediate delivery runs as a root mediation inside `RootMediationScope` through the same in-process dispatcher as processor delivery, so both paths carry the same cause (`MediationCauseSource.Outbox`), the same identity, and a `null` `Parent`. A command sent from an immediate reaction sees no staging ancestor. Immediate dispatch stays at-least-once: a crash after the handler succeeds and before the envelope is marked published delivers the envelope again from the outbox, so keep immediate handlers idempotent by keying projection writes on the message id or a domain idempotency key.

### Monitor background immediate dispatch

Background mode dispatches on a task after the commit, and `IOutboxImmediateDispatchMonitor` observes those dispatches so shutdown hooks and tests can wait for work that already started instead of sleeping for a fixed delay. Wait for every triggered dispatch to finish with `WaitForInFlightAsync`; the wait does not start new dispatches:

```csharp
var monitor = host.Services.GetRequiredService<IOutboxImmediateDispatchMonitor>();

await monitor.WaitForInFlightAsync(CancellationToken.None).ConfigureAwait(false);
```

`InFlightCount` reports the number of background immediate dispatches currently running, and `WaitForInFlightAsync` completes when every dispatch started before or during the wait has finished. Cancelling the wait token cancels waiting without cancelling the running dispatches. The outbox meter also records immediate dispatch: `litebus.outbox.immediate_dispatch.count` tags each envelope with outcome `published`, `failed`, `skipped`, or `timed_out`, and `litebus.outbox.immediate_dispatch.duration` records seconds per commit. Treat the non-`published` share as the processor fallback rate, and read a rising `timed_out` share as a `Timeout` shorter than the dispatch work. A failed or timed-out envelope logs a warning with the envelope id, contract name, and handler.

## Retry, Inspect, and Replay Rows

The outbox processor uses the shared `RetryOptions` policy from [Durable Inbox](inbox.md): `MaxAttempts` 5, `InitialDelay` 5 seconds, `MaxDelay` 5 minutes, `Exponential` backoff, and jitter that scales each calculated delay within plus or minus 20 percent. Configure a different policy with `UseProcessorOptions` and an `OutboxProcessorOptions` instance. For a publication window that starts inside a minute and reaches days, use an explicit schedule instead of a derived curve:

```csharp
Retry = new RetryOptions
{
    MaxAttempts = 6,
    Backoff = RetryBackoff.Schedule,
    Delays =
    [
        TimeSpan.FromSeconds(10),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(8)
    ]
}
```

An attempt past the end of the ladder repeats the last entry, `MaxDelay` does not clamp ladder entries, and jitter still applies within plus or minus 20 percent of the selected entry. An empty `Delays` list with `RetryBackoff.Schedule` is refused at composition, and `Delays` entries are ignored for `Fixed` and `Exponential` backoff. The module validates the ladder at build, so a misconfigured schedule fails at startup instead of at the first failed publication.

Read a failing row through `IOutboxManager`. `GetMessageAsync` returns the envelope with status, attempt count, handler target, and `LastError`; `QueryAsync` pages matching rows; `GetStatusCountsAsync` reports backlog by status; and `GetFailureSummaryAsync` returns one summary per contract name and version with failed or dead-lettered rows. Replay returns rows to `Pending` without rewriting payloads:

```csharp
var manager = host.Services.GetRequiredService<IOutboxManager>();

var replay = await manager.RequeueAsync([deadLetterId], CancellationToken.None).ConfigureAwait(false);

Console.WriteLine($"Requested {replay.Requested}, requeued {replay.Requeued}.");

await manager.RequeueDeadLettersAsync(CancellationToken.None).ConfigureAwait(false);
```

Fix the dispatch failure before replay, because a repaired row publishes on the next pass and an unrepaired row dead-letters again after a full retry cycle. Consumers still deduplicate the replayed publication, because the first attempt may have reached the broker before the failure that dead-lettered the row.

## Clean Up Published Rows

Published rows accumulate until a retention purge deletes them. `EnableCleanup` registers a background loop for that purge:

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
| `Retention` | `null` | Age at which published rows delete; `null` keeps every row |

With `Retention` unset, the loop deletes nothing. `IOutboxManager.RunRetentionPurgeAsync` runs the same purge on demand, returns the deleted row count, and throws `OutboxManagementException` when retention is unset or non-positive. `GetRetentionStatusAsync` reports the configured policy and the most recent cleanup outcome. Keep retention long enough to investigate publication failures from stored history before rows delete. Replay a dead-lettered row after you fix the failure cause, or purge the row explicitly through the manager when the payload itself is the fault.

## Next

- [Durable Messaging Walkthrough](walkthrough.md) -- stage an event and run the outbox processor end to end.
- [Transactional Writes](transactional-writes.md) -- commit domain rows and outbox rows in one transaction.
- [Ordering and Paged Fan-Out](ordering-and-fan-out.md) -- control dispatch order and concurrency for staged events.
- [Management Endpoints and Message States](../operations/management-endpoints.md) -- inspect failures and replay rows over HTTP.
