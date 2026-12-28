# Projections

A projection builds a read model from events without owning the write path for orders. You register a projection beside the other axes, and LiteBus runs it as an event handler over durable event identifiers.

Prerequisites: [Events](../mediation/events.md) and [Transactional Outbox](../durable-messaging/outbox.md).

## Why and When to Use

The write model stores orders the way commands change them. Screens and reports need the same facts shaped differently, such as an order list with carrier and tracking number, or a running balance per account. A projection turns each published event into read-model writes, and LiteBus applies those writes transactionally, once per event identifier, with deduplication and retry underneath. The projection stays a pure function from one event to writes, and the transaction runner owns storage, deduplication, and retries.

You choose a projection when a read model must follow published events and you can rebuild it from those events. Choose the stateless form when one event fully determines its writes. Choose the stateful form when the next row depends on the stored row. Choose an enriched form when the projection needs reference data loaded for the event before it computes writes. Do not put a projection on the transactional write path of a command, because a projection runs after the producing commit on the outbox and immediate dispatch paths, and its failure does not roll that commit back. Do not perform I/O inside a projection function, because retries call the function again and the runner must be able to re-run it safely.

The packages are `LiteBus.Projections` and `LiteBus.Projections.Abstractions` for the runtime, with `LiteBus.Projections.Storage.EntityFrameworkCore` and `LiteBus.Projections.Storage.Marten` for durable storage.

## Register Projections

Register projections through `AddProjections`, select exactly one storage implementation, and register the event handlers beside the other axes:

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Call `AddProjections` on the LiteBus builder | Required | No projection handler runs for any event |
| Select one projection storage | Required | Composition fails because projection storage is required |
| Register the projection type | Required | Events publish with no read-model writes |
| Register events with handlers in the same composition | Required | The projection handler never receives the event |

```csharp
services.AddLiteBus(builder =>
{
    builder.AddProjections(projections =>
    {
        projections.UseInMemoryStorage();
        projections.RegisterFromAssembly(typeof(OrderBalanceProjection).Assembly);
    });
    builder.AddEvents(events => events.RegisterFromAssembly(typeof(OrderPlacedEvent).Assembly));
});
```

`RegisterFromAssembly` discovers every concrete projection implementation in the assembly. Abstract types and open generic definitions are skipped because the container cannot instantiate them. Each projection is named from its `[SubscriberName]` attribute, falling back to the type name, and that name owns its processed-event tracking. Register one projection type once, because the same type under two names fails composition. To name a registration explicitly, register it by hand instead:

```csharp
builder.AddProjections(projections => projections
    .UseEntityFrameworkCoreStorage<ShopContext>()
    .RegisterStateless<OrderBalanceProjection, OrderBalance, Guid, OrderPlacedEvent>("shop.orders.balance")
    .RegisterStateful<OrderHistoryProjection, OrderHistory, Guid, OrderPlacedEvent>("shop.orders.history")
    .RegisterEnrichedStateless<InvoiceSummaryProjection, InvoiceSummary, string, InvoiceIssuedEvent, CustomerContext>("shop.invoices.summary")
    .RegisterEnrichedStateful<AccountBalanceProjection, AccountBalance, string, LedgerEntryPostedEvent, AccountContext>("shop.accounts.balance"));
```

The subscriber name recorded for per-handler outbox delivery comes from `[SubscriberName]` on the projection type, falling back to the registration name. Immediate dispatch follows `[DispatchImmediately]` on the projection type, as described under pairing with immediate outbox dispatch below. Renaming a projection starts its processed-event tracking over, so its events replay under the new name.

## Stateless Projections

A stateless projection maps one event to an ordered list of writes without reading stored state. Implement `IProjection<TReadModel, TKey, TEvent>` and return the writes for that event:

```csharp
public sealed class OrderBalanceProjection : IProjection<OrderBalance, Guid, OrderPlacedEvent>
{
    public IReadOnlyList<ProjectionWrite<OrderBalance, Guid>> Project(OrderPlacedEvent message)
    {
        return [new ProjectionWrite<OrderBalance, Guid>.Upsert(
            message.OrderId,
            new OrderBalance(message.OrderId, message.Total))];
    }
}
```

Return an empty list when the event produces no writes. A `null` list fails the handler instead of applying nothing.

`ProjectionWrite<TReadModel, TKey>` carries one atomic write:

| Write | Behavior |
| --- | --- |
| `Upsert(key, value)` | Inserts or unconditionally replaces the row at the key |
| `InsertIfAbsent(key, value)` | Inserts only when no row exists, so a redelivery never overwrites later state |
| `UpsertIfNewer(key, value, sourceVersion)` | Replaces only when the source version is strictly newer |
| `Delete(key)` | Deletes the row at the key when present |
| `DeleteWhere(predicate)` | Deletes every row matching the filter expression |

Use `InsertIfAbsent` for imports and replays where the first writer wins over a redelivery. The runner applies the returned writes in list order inside the projection transaction.

## Stateful Projections

A stateful projection names the affected keys first, then computes each row from its stored state. Implement `IStatefulProjection<TReadModel, TKey, TEvent>` with `KeysFor`, which returns the keys the event affects, and `Apply`, which receives each key, its current row or `null`, and the event:

```csharp
public sealed class OrderHistoryProjection : IStatefulProjection<OrderHistory, Guid, OrderPlacedEvent>
{
    public IReadOnlyList<Guid> KeysFor(OrderPlacedEvent message) => [message.OrderId];

    public OrderHistory? Apply(Guid key, OrderHistory? current, OrderPlacedEvent message)
    {
        return (current ?? new OrderHistory(key)).WithPlaced(message.Total);
    }
}
```

`Apply` returns the updated row, or `null` to delete the row when it exists. The runner loads the current row for each key from the store, passes it to `Apply`, and persists the result in the same projection transaction.

## Enriched Projections

When a pure projection needs reference data loaded for the event before computing writes, implement `IEnrichedProjection<TReadModel, TKey, TEvent, TContext>` or `IEnrichedStatefulProjection<TReadModel, TKey, TEvent, TContext>` alongside an `IMessageContextLoader<TEvent, TContext>`:

```csharp
public sealed class InvoiceSummaryProjection
    : IEnrichedProjection<InvoiceSummary, string, InvoiceIssuedEvent, CustomerContext>
{
    public IReadOnlyList<ProjectionWrite<InvoiceSummary, string>> Project(
        InvoiceIssuedEvent message,
        CustomerContext context)
    {
        return [new ProjectionWrite<InvoiceSummary, string>.Upsert(
            message.InvoiceId,
            new InvoiceSummary(message.InvoiceId, context.CustomerName, message.Total))];
    }
}
```

The loader loads the context once per mediation, and the handler wrappers for enriched projections take `IMessageContext<TContext>` through their constructors and read the loaded value from it. The projection function still receives the context as a plain parameter and performs no I/O. The stateful enriched form mirrors the stateful form with the context added: `KeysFor(message, context)` names the keys, and `Apply(key, current, message, context)` computes each next row. Startup composition validation reports a missing or ambiguous context loader for an enriched projection, and transactional retries reuse the same loaded context instead of loading it again.

## Deduplication, Event Identifiers, and Retries

The handler deduplicates on a durable event identifier. The transaction runner records the processed identifier per projection name and skips an event it already applied, so a redelivered event produces no second write. The writes and the processed marker commit in one projection transaction, and the runner retries the whole attempt on failure, which makes a retry safe to re-run from the same event and the same loaded context.

By default the identifier comes from the execution context: the outbox envelope identifier when the event runs as an outbox dispatch, else the mediation cause. A mediation with neither carries no durable identifier, and projecting it would deduplicate unrelated events against each other, so the resolver throws and the registration must pass a selector instead:

```csharp
projections.RegisterStateless<OrderBalanceProjection, OrderBalance, Guid, OrderPlacedEvent>(
    "shop.orders.balance",
    static message => message.EventId);
```

Pass the selector only when the event cannot arrive through the outbox with a cause. Everywhere else the context default keeps the identifier stable across process restarts.

Failure behavior depends on the delivery path. When the event arrives through the outbox or through immediate dispatch, the handler runs after the business write commits, so a projection failure does not roll back the producing command, and the envelope retry owns the redelivery. Published directly in process before the commit, a projection failure propagates to the publisher.

## Storage

Select exactly one storage implementation per composition:

| Store | Register with | Holds |
| --- | --- | --- |
| In-memory | `UseInMemoryStorage()` | Rows and processed identifiers in process memory, for tests and local hosts |
| Entity Framework Core | `UseEntityFrameworkCoreStorage<ShopContext>()` | Rows and tracking in the application database context |
| Marten | `UseMartenProjections()` | Rows and tracking in the application document store |

The Entity Framework Core context implements `IProjectionDbContext`. The runner creates one context per attempt through the registered `IDbContextFactory<TContext>`. When the host instead registers contexts with `AddDbContext<TContext>`, the runner creates a fresh scope per retry attempt through `IServiceScopeFactory`, so each attempt still runs on its own context. The runner loads stateful keys in one tracked query for every distinct key instead of one lookup per key. Composite keys resolve through member-name extraction, where each primary-key property is read from the key member with the same name. When the key shape cannot be matched by name, such as a packed string, implement `IProjectionKeyAccessor<TKey>` and register it through the storage options:

```csharp
public sealed class OrderKeyAccessor : IProjectionKeyAccessor<PackedOrderKey>
{
    public object?[] ToKeyValues(PackedOrderKey key) => [key.TenantCode, key.OrderNumber];
}

projections.UseEntityFrameworkCoreStorage<ShopContext>(
    options => options.KeyAccessors.Register(new OrderKeyAccessor()));
```

The Marten store resolves the `IDocumentStore` from the container, and the application registers Marten itself with `AddMarten` against its own store configuration.

## Pair with Immediate Outbox Dispatch

`ProjectionModule` registers one handler per projection into the shared message registry with the projection's subscriber name, so a published event fans out to each projection through the normal event pipeline. Put `[DispatchImmediately]` on the projection type to dispatch that projection right after the producing commit, ahead of the outbox processor poll. Immediate dispatch for a handler requires per-handler delivery on the outbox side. When the event arrives through the outbox with per-handler delivery enabled, each projection gets its own envelope with its own retry, dead letter, and replay, addressed by the subscriber name carried on the handler descriptor. A projection that needs the slower poll cadence leaves the attribute off and runs through the processor like every other handler.

## Next

- [Transactional Outbox](../durable-messaging/outbox.md) for the dispatch path that feeds projections, including immediate dispatch after the commit.
- [Events](../mediation/events.md) for how published events reach each projection handler.
- [Entity Framework Core Storage](../integrations/storage/ef-core.md) for the application context the Entity Framework Core projection store writes through.
