# Durable Messaging

Durable messaging stores accepted commands and events so a background processor can finish the work after a crash or restart. This page compares in-process mediation, the durable inbox, the transactional outbox, and sagas, then states the delivery, leasing, clock, contract, and schema rules that every durable path shares.

Prerequisites: [Core Mediation](../mediation/README.md) for in-process handlers, and [Commands](../mediation/commands.md) for command types.

## Why and When to Use

In-process mediation runs a handler during the caller's `SendAsync` or `PublishAsync` invocation. If the process stops while that handler runs, the work is lost and no record of the accepted message remains. Durable messaging writes the message to a store first, returns a receipt that confirms storage, and lets a background processor execute or publish the stored row later under a lease with retries and dead-lettering.

Choose a durable path when an accepted command must still run after the accepting process restarts, when an event must publish only if the state change beside it commits, or when operators need to inspect, retry, and replay failed work from stored rows. Do not choose a durable path when the caller needs the handler result in the same response, because durable receipts confirm storage rather than a business result and the inbox accepts only commands without a result. Do not choose one when the side effect requires exactly-once execution, because durable delivery is at-least-once and handlers must tolerate a repeated run.

## Choose a Path

| Path | Store and execution | Survives a crash | Choose when |
| --- | --- | --- | --- |
| In-process mediation | `SendAsync` and `PublishAsync` run handlers now | No | The caller needs the result now |
| Durable inbox | `IInbox.AcceptAsync` stores; `IInboxProcessor` executes later | Yes | Accepted work must run after a restart |
| Transactional outbox | `IOutbox.EnqueueAsync` stores with the state change; the processor publishes later | Yes | Publication must commit with the change |
| Saga | Inbox delivery loads and saves saga state around each command | Yes | A multi-step workflow tracks correlated progress |

The inbox and the outbox are opt-in modules. Plain `SendAsync`, `QueryAsync`, and `PublishAsync` calls stay in process and never touch a durable store. A saga builds on inbox delivery: it keeps durable state keyed by correlation and runs through the inbox processor, and delayed wakeups for a saga run through the outbox scheduler. See [Sagas](sagas.md) for the saga model.

## Register a Durable Path

A working durable path registers four items inside one module builder: contracts for every stored message type, one storage adapter, one dispatcher, and the processor loop when the generic host should run it. Storage and dispatch register inside `AddInbox` and `AddOutbox` through `Use*` extensions on the axis builder.

```csharp
builder.AddInbox(inbox =>
{
    inbox.Contracts.Register<ProcessPaymentCommand>(
        name: "payments.commands.process-payment",
        version: 1);

    inbox.UseInMemoryStorage();
    inbox.UseInProcessDispatch();
    inbox.EnableInboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
});
```

| Registration | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Contracts for each stored type | Required | The writer cannot resolve a contract name and version, so accept and enqueue fail |
| Storage (`Use*Storage`) | Required | Composition fails because no store backs the module |
| Dispatcher (`Use*Dispatch`) | Required with the processor | Processor enablement fails at build; analyzer LB1014 reports it earlier |
| Processor loop (`Enable*Processor`) | Optional | Rows accumulate and nothing executes until a host runs `ProcessPendingAsync` |

In-memory storage keeps rows in one process. Use it for tests and single-process development, and use a database-backed store when work must survive a restart or run on more than one worker.

## Delivery Semantics

### At-least-once delivery

Durable paths persist before execution or publication completes, so a crash, lease expiry, or broker redelivery can run the same logical message more than once. The inbox commits a row at accept time and execution happens later in the processor. The outbox commits a row at enqueue time, often inside the same database transaction as the domain change, and publication happens later in the processor. In both cases the receipt confirms storage, not the handler result or the broker publication.

Make handlers and consumers idempotent for repeated delivery. Use a tenant-scoped idempotency key through `InboxAcceptMetadata.Idempotency` or `OutboxEnqueueMetadata.Idempotency`, natural keys in domain stores, and broker message identifiers where a broker supports deduplication. A crash after a handler runs but before terminal state persists causes a repeat execution on the next lease. A crash after a broker publish but before terminal state persists causes a repeat publication.

| Step | API | Committed when |
| --- | --- | --- |
| Inbox accept | `IInbox.AcceptAsync` | The row is visible in the store |
| Inbox execute | `IInboxProcessor` through `IInboxDispatcher` | Terminal status persists after dispatch |
| Outbox enqueue | `IOutbox.EnqueueAsync` | The row is stored, with the domain change when transactional |
| Outbox publish | `IOutboxProcessor` through `IOutboxDispatcher` | Terminal published, failed, or dead-lettered state persists |

Analyzer LB1004 reports a command with a result passed to the inbox at compile time. Only `ICommand` types without a result may be accepted, because the processor discards handler results.

### Leases and fencing

Processors lease due rows in batches. Each lease records a `LeaseOwner` and a monotonic `LeaseGeneration` on the row, and heartbeat renewal extends the lease while a long dispatch runs. When a lease expires, another worker may lease the same row with a higher generation. Terminal persist and lease renewal match on both owner and generation, so a stale worker cannot overwrite or renew a row that a newer lease owns. The processor appends a session suffix to a configured `LeaseOwner` value, so two instances that share one configured owner still fence each other by generation.

`LeaseHeartbeatInterval` defaults to 15 seconds and must be at most half of `LeaseDuration`; zero disables renewal. When heartbeat renewal fails during dispatch, the processor persists a retryable failed outcome instead of leaving the row in a processing state. When shutdown cancels a dispatch, the processor releases that lease back to pending, or to failed when the row already carries an error, without spending an attempt. Drain never cancels dispatch: the final pass runs with the uncancelled host token so in-flight messages complete and persist.

### Shutdown and terminal persist

`HonorShutdownTokenOnPersist` on the processor options controls whether terminal persist observes the shutdown token. The default `false` passes `CancellationToken.None` to terminal persist, so persist completes during shutdown and the risk of a duplicate dispatch stays lower, at the cost of a shutdown that waits for the persist to finish. Set `true` only with a documented operator drain policy: shutdown stops faster, and a persist cancelled mid-write leaves the row leased until expiry, which raises the duplicate risk on reclaim.

### Clocks: database clock and `TimeProvider`

Stores with a database clock use that clock for lease visibility checks. The PostgreSQL and relational Entity Framework Core stores read the database clock by default, so a skewed application clock cannot lease rows from the future. When you supply a `TimeProvider` other than `TimeProvider.System`, those stores read that provider for lease statements instead. You register the shared clock on the messaging builder with `UseTimeProvider`, and stores without a database clock read the registered `TimeProvider`, with `TimeProvider.System` as the default. Retry visibility, lease expiry, and scheduled visibility all compare timestamps from the store clock, so keep every worker on the same clock source per store.

### Contracts and serialization

Every stored message type needs a stable contract name and version before a writer can accept it. Register the type on the module builder with `Contracts.Register<TMessage>(name, version)`, or declare `[MessageContract(name, version)]` on the type and scan its assembly with `RegisterFromAssembly` during module configuration. When an attribute and an explicit registration both supply a contract, the name and version must match. Closed generic types work when each closed shape is registered; open generic contract definitions are rejected because a persisted payload must map back to one concrete type.

Payloads serialize through `IMessageSerializer`, with `SystemTextJsonMessageSerializer` and `JsonSerializerDefaults.Web` as the default. The serializer options decide the wire format of every stored payload, so state the format at composition on the messaging builder when other systems read the payloads. Setting a custom serializer and custom options together fails composition, because two payload formats would leave the applied format undefined. Existing rows are not rewritten when the serializer changes, so drain the backlog before changing it, or keep a serializer that reads both shapes. JSON failures surface as `MessageSerializationException`.

```csharp
liteBus.AddMessaging(messaging => messaging
    .UseSerializerOptions(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = null
    }));
```

### Schema versions

PostgreSQL inbox tables use schema version 1. PostgreSQL outbox tables use schema version 2, which adds the nullable `handler` column that per-handler delivery writes; `EnsureAsync` upgrades version 1 outbox tables automatically. PostgreSQL saga tables use schema version 2, and `EnsureAsync` upgrades version 1 saga tables automatically. The schema manager validates the complete current shape and does not mutate incompatible shapes beyond those upgrades. `IInboxManager.GetSchemaInfoAsync` and `IOutboxManager.GetSchemaInfoAsync` report the expected and recorded versions for the configured store. Table schema version describes stored columns and indexes; contract version on each row describes the payload shape.

### Transactional writes

`IInbox.AcceptAsync` and `IOutbox.EnqueueAsync` commit at once through the singleton store. When a handler must persist domain state and durable rows in one database transaction, use `ITransactionalInbox` or `ITransactionalOutbox` on PostgreSQL, or the `ITransactionalInbox<TContext>` and `ITransactionalOutbox<TContext>` variants over your EF Core `DbContext`. See [Transactional Writes](transactional-writes.md) for registration and API choice.

## Next

- [Durable Messaging Walkthrough](walkthrough.md) -- run one refund from acceptance to replay.
- [Durable Inbox](inbox.md) -- accept commands, tune leases and retries, and replay dead letters.
- [Transactional Outbox](outbox.md) -- enqueue events with domain changes and publish them later.
- [Transactional Writes](transactional-writes.md) -- commit domain rows and durable rows in one transaction.
