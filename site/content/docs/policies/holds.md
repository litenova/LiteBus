# Concurrency Holds

A concurrency hold turns a race between two mediations into a declared order. You declare the hold on the message, and LiteBus acquires it before the handler reads state and releases it after the unit of work finishes, so a competing mediation waits or ends as a conflict instead of interleaving with the holder.

Prerequisites: [The Handler Pipeline](../mediation/pipeline.md) and [Commands](../mediation/commands.md).

## Why and When to Use

Two mediations read the same order state at the same time. Each computes a new total from the state it read, each writes its result, and the second write silently overwrites the first. No exception reports the loss, because neither mediation saw a conflicting write while it ran. A hold closes that window: mediations that declare the same exclusive key run one at a time per key, while mediations for different orders still run in parallel. Shared holds let readers overlap, and an exclusive hold keeps writers apart.

You choose a hold when a handler reads state, computes from it, and writes back within one mediation, and a concurrent mediation for the same key would compute from the same stale state. Refunding an order twice, fulfilling one shipment from two commands, and closing a cart while another command adds to it are hold-shaped problems. Do not choose a hold for a repeat of the same intent, because that problem belongs to [Command Idempotency](idempotency.md), which answers the repeat without running the handler. Do not choose a hold where optimistic concurrency already fits, because a version check at save time is cheaper than serializing every writer. Optimistic concurrency detects the conflict after the work is done and fails one writer, which suits low contention and a caller that can retry. A hold prevents the interleaving before any read happens, which suits high contention on one key and logic that cannot survive a restart mid-computation. Do not declare holds on every message by habit, because each hold narrows concurrency for its key.

## Declare a Hold

A message states its holds with a `HoldDeclaration`, usually through an `IHoldDefinition<TMessage>` definition class so the declaration sits with the message definition:

```csharp
public sealed class RefundOrderHoldDefinition : IHoldDefinition<RefundOrder>
{
    public HoldDeclaration Hold =>
        HoldDeclaration.Exclusive<RefundOrder>(command => $"order:{command.OrderId}");
}
```

| Factory | Holds acquired |
| --- | --- |
| `None()` | No holds, so the message reaches its handler unchanged |
| `Shared<TMessage>(key selector)` | One shared hold per mediation, so readers overlap |
| `Exclusive<TMessage>(key selector)` | One exclusive hold per mediation, so writers run one at a time |
| `Multiple<TMessage>(key selector)` | Every `HoldKey` the selector projects, each with its own mode |

Two settings tune every factory. `Patience` is the longest time acquisition waits before failing. It defaults to five seconds through `HoldDeclaration.DefaultPatience` and must be positive. `ConflictRefusalCode` names the refusal reported on timeout. It defaults to `litebus.hold.conflict` through `HoldDeclaration.DefaultConflictRefusalCode`. A message with no declaration, an explicit `None`, a declaration exemption covering holds, or a selector that projects an empty key list acquires nothing, and none of those cases is an error.

Declare one key per contended aggregate. The key selector is a pure projection over the message, so derive the key from identity fields such as an order id or a shipment id. Keep the key stable across the two mediations that must exclude each other, because different keys never contend.

## Wire Holds with UseHolds

One call on the messaging builder registers the whole mechanism:

```csharp
registry.AddMessaging(messaging => messaging.UseHolds());
```

`UseHolds()` registers a hold pre-handler once as an open generic covering every message, a release completion handler that disposes the acquired lease, and the in-process hold provider as the default `IHoldProvider`. The call is idempotent, so a second call on the same builder registers nothing twice. It also maps the default conflict code to a retryable conflict refusal, so a patience timeout ends the mediation as a conflict carrying `litebus.hold.conflict`. A declaration with a custom conflict code needs its own refusal mapping to the conflict kind for transports to answer it as a conflict.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Call `UseHolds()` on the messaging builder | Required | A message that declares holds faults with `holds.provider.missing` |
| Register a provider for multi-process hosting | Required for that case | Holds coordinate inside one process only |
| Map a custom conflict code to the conflict kind | Required for that case | The timeout ends as a refusal transports treat as a client error |

An application provider replaces the default by registering its own `IHoldProvider` over it. The composition model reports which implementation is in effect.

## Acquisition Order and the Transaction Boundary

The pre-handler runs at `HandlerPriorities.HoldAcquire`, after validation, authorization, idempotency, audit setup, and timestamp stamping, and before the main handler reads anything. It reads the declaration through the message metadata accessor for the runtime message type, orders the keys canonically, and acquires them through one `HoldAcquireRequest` carrying the keys, the patience, and the conflict refusal code. Keys are deduplicated and sorted ordinally by key before acquisition. Two commands that share keys therefore acquire them in the same order and cannot deadlock waiting on each other. Without canonical ordering, one command could hold the first key and wait for the second while another command holds the second key and waits for the first.

Release runs at `HandlerPriorities.HoldRelease`, strictly after the unit of work finished. That ordering is the point of the feature. A hold spans the handler body and the commit boundary, so no competing mediation reads the state the holder changed until the holder's transaction has committed or rolled back. The release handler disposes the lease stored in the ambient execution context.

A timeout raises `HoldConflictException` inside the stage. The registered refusal classifier ends the mediation as a conflict refusal carrying the declaration's code, and the timeout never escapes as an unhandled exception. A message that declares holds with no `IHoldProvider` registered is a configuration fault rather than a refusal. It ends the mediation as a `MessageFaultException` with the code `holds.provider.missing`.

## Choose a Provider

`IHoldProvider` is the port. It has one operation, and the returned handle releases every acquired hold on disposal:

```csharp
public interface IHoldProvider
{
    Task<IAsyncDisposable> AcquireAsync(
        HoldAcquireRequest request,
        CancellationToken cancellationToken = default);
}
```

`InProcessHoldProvider` is the default that `UseHolds()` registers. It guards each key with an in-process reader-writer gate. Shared holders overlap while no exclusive holder owns the gate, and an exclusive hold waits until every shared holder leaves. Gates are created on first use and kept for the life of the provider, which is safe to register as a singleton. The provider coordinates work inside one process only. Continuous shared load can delay an exclusive waiter until its patience expires, because waiters retry in scheduling order rather than arrival order.

`PostgreSqlHoldProvider` coordinates across replicas. Register it at the root composition boundary with `UsePostgreSqlHolds()` alongside the PostgreSQL defaults:

```csharp
services.AddLiteBus(liteBus =>
{
    liteBus.UsePostgreSqlHolds();
});
```

It takes transaction-scoped advisory locks on the connection and transaction the current unit of work exposes. Exclusive keys take `pg_advisory_xact_lock`, and shared keys take `pg_advisory_xact_lock_shared`. PostgreSQL releases transaction-scoped locks atomically on commit or rollback, so the returned handle performs no unlock and every hold outlives the commit boundary it protects. The provider needs no extra tables and no extra connections. The application still registers and activates the ambient transaction provider as part of its unit of work, because without one there is no transaction to bind the locks to.

| Deployment shape | Provider | Coordination scope |
| --- | --- | --- |
| One process | `InProcessHoldProvider` | Work inside that process |
| Several replicas, one PostgreSQL database | `PostgreSqlHoldProvider` | Replicas through advisory locks |

Choose the provider by deployment shape rather than by message. One process runs on `InProcessHoldProvider`. Several replicas writing to one database use `PostgreSqlHoldProvider`, so the lock, the reads, and the commit share one transaction. Both providers run the same contract cases for timeout, overlap, and ordering.

## Next

- [Command Idempotency](idempotency.md) for answering a repeat of the same intent instead of ordering competing intents.
- [The Handler Pipeline](../mediation/pipeline.md) for the hold acquisition and release stages among the other stages.
- [PostgreSQL Storage](../integrations/storage/postgresql.md) for the transaction provider the PostgreSQL hold provider binds to.
