# Holds

A hold is a named concurrency gate a message acquires before its handler reads state and releases after the unit of work finishes. Holds turn a race between two mediations into a declared order: shared holds let readers overlap, an exclusive hold keeps writers apart, and a mediation that cannot acquire its holds in time ends as a conflict refusal instead of interleaving with the holder. This page covers how to declare holds, how `UseHolds()` wires acquisition and release into the pipeline, and which provider to register for in-process and PostgreSQL deployments.

It assumes the stage model from [The Handler Pipeline](handler-pipeline.md) and the priority bands from [Handler Priority](handler-priority.md).

## Declaring Holds

A message states its holds with a `HoldDeclaration`, usually through an `IHoldDefinition<TMessage>` definition class so the declaration sits with the message definition:

```csharp
public sealed class PlaceOrderHoldDefinition : IHoldDefinition<PlaceOrderCommand>
{
    public HoldDeclaration Hold =>
        HoldDeclaration.Exclusive<PlaceOrderCommand>(command => command.OrderId);
}
```

`HoldDeclaration` offers four factories:

| Factory | Holds acquired |
| --- | --- |
| `None()` | No holds. The message reaches its handler unchanged. |
| `Shared<TMessage>(key, patience, conflictRefusalCode)` | One shared hold whose key is projected from the message. |
| `Exclusive<TMessage>(key, patience, conflictRefusalCode)` | One exclusive hold whose key is projected from the message. |
| `Multiple<TMessage>(keys, patience, conflictRefusalCode)` | Every `HoldKey` the selector projects from the message, each with its own mode. |

Two settings tune every factory. `Patience` is the longest time acquisition waits before failing; it defaults to five seconds (`HoldDeclaration.DefaultPatience`) and must be positive. `ConflictRefusalCode` names the refusal reported on timeout; it defaults to `litebus.hold.conflict` (`HoldDeclaration.DefaultConflictRefusalCode`).

A message with no declaration, an explicit `None`, a declaration exemption covering holds, or a selector that computes an empty key list acquires nothing. None of those cases is an error.

## Wiring with UseHolds

One call on the messaging builder registers the whole mechanism:

```csharp
registry.AddMessaging(messaging => messaging.UseHolds());
```

`UseHolds()` registers three things. A hold pre-handler, once, as an open generic, covers every message. A release completion handler disposes the acquired lease. The in-process hold provider registers as the default implementation of the `IHoldProvider` port. The call is idempotent: a second call on the same builder registers nothing twice. It also maps the default conflict code to a retryable conflict refusal, so a patience timeout ends the mediation as a conflict carrying `litebus.hold.conflict`. A declaration with a custom conflict code needs its own `Refusals.Map` entry to the conflict kind for transports to answer it as a conflict.

An application provider replaces the default by registering its own `IHoldProvider` over it. The composition model reports which implementation is in effect.

## Acquisition Order and the Transaction Boundary

The pre-handler runs at `HandlerPriorities.HoldAcquire`, after validation, authorization, idempotency, audit setup, and timestamp stamping, and before the main handler reads anything. It reads the declaration through the message metadata accessor for the runtime message type, orders the keys canonically, and acquires them through one `HoldAcquireRequest(keys, patience, conflictRefusalCode)`. Keys are deduplicated and sorted ordinally by key before acquisition, so two commands that share keys always acquire them in the same order and cannot deadlock waiting on each other.

Release runs at `HandlerPriorities.HoldRelease`, strictly after the unit of work finished. That ordering is the point of the feature: a hold spans the handler body and the commit boundary, so no competing mediation reads the state the holder changed until the holder's transaction has committed or rolled back. The release handler disposes the lease stored in the ambient execution context.

A timeout raises `HoldConflictException` inside the stage. The registered refusal classifier ends the mediation as a conflict refusal carrying the declaration's code; the timeout never escapes as an unhandled exception. A message that declares holds with no `IHoldProvider` registered is a configuration fault, not a refusal: it ends the mediation as a `MessageFaultException` with code `holds.provider.missing`.

## Providers

`IHoldProvider` is the port. It has one operation:

```csharp
public interface IHoldProvider
{
    Task<IAsyncDisposable> AcquireAsync(
        HoldAcquireRequest request,
        CancellationToken cancellationToken = default);
}
```

The returned handle releases every acquired hold on disposal. Providers run the same contract tests from `LiteBus.Storage.Testing`, including the timeout, overlap, and ordering cases.

`InProcessHoldProvider` is the default `UseHolds()` registers. It guards each key with an in-process reader-writer gate: shared holders overlap while no exclusive holder owns the gate, and an exclusive hold waits until every shared holder leaves. Gates are created on first use and kept for the life of the provider, which is safe to register as a singleton. The provider coordinates work inside one process only. Continuous shared load can delay an exclusive waiter until its patience expires, because waiters retry in scheduling order rather than arrival order.

`PostgreSqlHoldProvider` coordinates across replicas. Register it at the root composition boundary with `UsePostgreSqlHolds()` alongside the PostgreSQL defaults:

```csharp
services.AddLiteBus(liteBus =>
{
    liteBus.UsePostgreSqlHolds();
    // ...
});
```

It takes transaction-scoped advisory locks on the connection and transaction the current unit of work exposes: `pg_advisory_xact_lock` for exclusive keys and `pg_advisory_xact_lock_shared` for shared keys. PostgreSQL releases transaction-scoped locks atomically on commit or rollback, so the returned handle performs no unlock and every hold outlives the commit boundary it protects. The provider needs no extra tables and no extra connections. The application still registers and activates the ambient transaction provider as part of its unit of work; without one there is no transaction to bind the locks to.

Choose the provider by deployment shape, not by message: one process can run on `InProcessHoldProvider`, and several replicas writing to one database use `PostgreSqlHoldProvider` so the lock, the reads, and the commit share one transaction.
