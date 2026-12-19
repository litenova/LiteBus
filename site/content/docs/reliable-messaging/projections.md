# Projections

A projection builds a read model from events without owning the write path. The projection stays a pure function from one event to read-model writes, and LiteBus runs it as an event handler with deduplication and a transactional store underneath.

> **This page is for** developers who maintain read models that follow published events.
>
> **After reading it** you can register stateless and stateful projections, choose their storage, and predict what a redelivered event does. For the durable path that feeds them, start with [Outbox](outbox.md).

**Packages:** `LiteBus.Projections`, `LiteBus.Projections.Abstractions`, `LiteBus.Projections.Storage.EntityFrameworkCore`, `LiteBus.Projections.Storage.Marten`

## Register

Register projections beside the other axes through `AddProjections`, then select one storage implementation:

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

`RegisterFromAssembly` discovers every concrete `IProjection<TReadModel, TKey, TEvent>`, `IStatefulProjection<TReadModel, TKey, TEvent>`, `IEnrichedProjection<TReadModel, TKey, TEvent, TContext>`, and `IEnrichedStatefulProjection<TReadModel, TKey, TEvent, TContext>` implementation in the assembly. Each projection is named from its `[SubscriberName]` attribute, falling back to the type name. Abstract types and open generic definitions are skipped because the container cannot instantiate them. Register one projection once: the same projection type under two names fails composition with `LiteBusConfigurationException` because its handler cannot choose between them.

To name a registration explicitly, or to pass an event identifier selector, register it by hand instead:

```csharp
builder.AddProjections(projections => projections
    .UseEntityFrameworkCoreStorage<ShopContext>()
    .RegisterStateless<OrderBalanceProjection, OrderBalance, Guid, OrderPlacedEvent>("shop.orders.balance")
    .RegisterStateful<OrderHistoryProjection, OrderHistory, Guid, OrderPlacedEvent>("shop.orders.history")
    .RegisterEnrichedStateless<InvoiceSummaryProjection, InvoiceSummary, string, InvoiceIssuedEvent, CustomerContext>("shop.invoices.summary")
    .RegisterEnrichedStateful<AccountBalanceProjection, AccountBalance, string, LedgerEntryPostedEvent, AccountContext>("shop.accounts.balance"));
```

The subscriber name recorded for per-handler outbox delivery comes from `[SubscriberName]` on the projection type, falling back to the registration name. Immediate dispatch follows `[DispatchImmediately]` on the projection type. Each projection keeps its processed-event tracking under its own name, so renaming a projection replays its events.

## Stateless and Stateful

A stateless projection maps one event to an ordered list of writes without reading stored state:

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

A stateful projection names the affected keys first, then computes each row from its stored state:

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

`Apply` returns the updated row, or `null` to delete the row when it exists. Return an empty write list from a stateless projection when the event produces no writes; a `null` list fails the handler instead. When the event arrives through the outbox or through immediate dispatch, the handler runs after the business write commits, so a projection failure does not roll back the producing command. Published directly in process before the commit, a projection failure propagates to the publisher.

## Enriched Projections

When a pure projection needs reference data loaded for the event before computing writes, implement `IEnrichedProjection<TReadModel, TKey, TEvent, TContext>` or `IEnrichedStatefulProjection<TReadModel, TKey, TEvent, TContext>` alongside an `IEventContextLoader<TEvent, TContext>`:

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

LiteBus wraps enriched projections in `EnrichedStatelessProjectionHandler` and `EnrichedStatefulProjectionHandler`, which take `IMessageContext<TContext>` through their constructors. That keeps the projection pure while letting startup composition validation (`PipelineContractException`) and compile-time analyzers (`LB1033`, `LB1034`) verify that an unambiguous context loader exists for `(TEvent, TContext)`, and ensures transactional retries reuse the same loaded context.

## Writes and Redelivery

`ProjectionWrite<TReadModel, TKey>` carries one atomic write:

| Write | Behavior |
| --- | --- |
| `Upsert(key, value)` | Inserts or unconditionally replaces the row at the key. |
| `InsertIfAbsent(key, value)` | Inserts only when no row exists at the key, so a redelivered event never overwrites a later state. |
| `UpsertIfNewer(key, value, sourceVersion)` | Replaces the row only when the source version is strictly newer than the stored version, guarding against out-of-order regression. |
| `Delete(key)` | Deletes the row at the key when present. |
| `DeleteWhere(predicate)` | Deletes every row matching the filter expression. |

```csharp
public IReadOnlyList<ProjectionWrite<OrderBalance, Guid>> Project(OrderPlacedEvent message)
{
    return [new ProjectionWrite<OrderBalance, Guid>.InsertIfAbsent(
        message.OrderId,
        new OrderBalance(message.OrderId, message.Total))];
}
```

An `InsertIfAbsent` that finds the key already present leaves the stored row unchanged. Use it for imports and replays where the first writer wins over a redelivery.

Redeliveries of the same event identifier are deduplicated by the transaction runner: the runner records the processed event identifier per projection name and skips an event it already applied.

## Event Identifier

The handler deduplicates on a durable event identifier. By default it reads the identifier from the execution context: the outbox envelope identifier when the event runs as an outbox dispatch, else the mediation cause. A mediation with neither carries no durable identifier, and projecting it would deduplicate unrelated events against each other, so the resolver throws and the registration must pass a selector instead:

```csharp
projections.RegisterStateless<OrderBalanceProjection, OrderBalance, Guid, OrderPlacedEvent>(
    "shop.orders.balance",
    static message => message.EventId);
```

Pass the selector only when the event cannot arrive through the outbox with a cause. Everywhere else the context default keeps the identifier stable across process restarts.

## Storage

Select exactly one storage implementation per composition. The in-memory store is process-local, for tests and local hosts:

```csharp
projections.UseInMemoryStorage();
```

The Entity Framework Core store persists rows and processed-event tracking in the application database context:

```csharp
projections.UseEntityFrameworkCoreStorage<ShopContext>();
```

The context implements `IProjectionDbContext`. The runner creates one context per attempt through the registered `IDbContextFactory<TContext>`. When the host instead registers contexts with `AddDbContext<TContext>`, the runner creates a fresh scope per retry attempt through `IServiceScopeFactory`, so each attempt still runs on its own context.

The Marten store persists rows and processed-event tracking in the application document store:

```csharp
projections.UseMartenProjections();
```

The application registers Marten itself with `AddMarten` against its own store configuration, and LiteBus resolves the `IDocumentStore` from the container. `MartenProjectionStoreOptions` currently carries no settings.

The Entity Framework Core runner loads stateful keys in one tracked query for every distinct key instead of one lookup per key. Composite keys resolve through member-name extraction: each primary-key property is read from the key member with the same name. When the key shape cannot be matched by name, such as a packed string, implement `IProjectionKeyAccessor<TKey>` and register it in `ProjectionKeyAccessorRegistry`:

```csharp
public sealed class OrderKeyAccessor : IProjectionKeyAccessor<PackedOrderKey>
{
    public object?[] ToKeyValues(PackedOrderKey key) => [key.TenantCode, key.OrderNumber];
}

projections.UseEntityFrameworkCoreStorage<ShopContext>(options => options.KeyAccessors.Register(new OrderKeyAccessor()));
```

## Delivery Through the Outbox

`ProjectionModule` registers one `StatelessProjectionHandler` or `StatefulProjectionHandler` per projection into the shared message registry with the projection's subscriber name, so a published event fans out to each projection through the normal event pipeline. When the event arrives through the outbox with per-handler delivery enabled, each projection gets its own envelope with its own retry, dead letter, and replay, addressed by the subscriber name carried on the handler descriptor rather than the adapter's full type name.

## Next

- [Outbox](outbox.md) for the dispatch path that feeds projections
- [Immediate dispatch](immediate-dispatch.md) for post-commit delivery ahead of the processor poll
- [Dependency Graph](../architecture/dependency-graph.md) for the projection storage packages and their roles
