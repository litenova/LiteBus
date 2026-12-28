# Unit of Work and Domain Events

The unit of work commits staged aggregate changes and outbox rows together after a successful mediation. Domain events record facts on the aggregate during handling, and LiteBus stages or publishes them at the transaction boundary so persistence and reaction stay aligned.

Prerequisites: [Commands](commands.md) and [Transactional Outbox](../durable-messaging/outbox.md).

## Why and When to Use

Publish a shipment notification before the order update commits, and a failed commit leaves a customer told about a shipment that never persisted. Commit the order and publish from separate transactions, and a process crash between the two loses the notification or repeats it. The unit of work boundary prevents both outcomes: handlers stage work, completion handlers stage events into the outbox, and one commit at `HandlerPriorities.UnitOfWork` persists aggregate changes and outbox rows together.

Use this page when a handler changes state through a store and raises facts other parts of the system react to. Skip a unit of work for a read-only query handler that stages nothing. Do not commit from a post-handler: when the main handler throws, post-handlers never run, so a commit there cannot handle the failure, and work written afterward lands outside the transaction.

Dispatch timing decides where reactions run relative to the commit:

| Timing | Use when | Trade-off |
| --- | --- | --- |
| Before commit | Reactions must join the same transaction | Reaction failures roll back the command |
| After commit | Reactions can run after state is saved | Reaction failures need retry or redelivery |
| After commit with outbox fallback | Reactions should run at once, with redelivery on a miss | Needs per-handler delivery and monitoring |
| Outbox only | Publication must survive process failure | Needs an outbox table and a processor |

For events that leave the process or update state outside the aggregate, the outbox is the safest default. Store the outbox row in the same transaction as the aggregate change and publish it from a background processor.

## Commit Staged Work with IUnitOfWork

Register the application unit of work with `UseUnitOfWork<TUnitOfWork>()` on the command or query builder. LiteBus resolves the unit of work from the mediation scope and calls `CommitAsync` once per mediation that ended with `MediationOutcome.Succeeded`. LiteBus never opens or owns the transaction. Your implementation commits the work the handler staged.

```csharp
public sealed class OrderUnitOfWork : IUnitOfWork
{
    private readonly OrdersDbContext _dbContext;

    public OrderUnitOfWork(OrdersDbContext dbContext) => _dbContext = dbContext;

    public Task CommitAsync(CancellationToken cancellationToken) =>
        _dbContext.SaveChangesAsync(cancellationToken);
}
```

```csharp
liteBus.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(PlaceOrder).Assembly)
    .UseUnitOfWork<OrderUnitOfWork>());

liteBus.AddQueries(queries => queries
    .RegisterFromAssembly(typeof(GetOrderSummary).Assembly)
    .UseUnitOfWork<OrderUnitOfWork>());
```

| Registration | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `UseUnitOfWork<TUnitOfWork>()` on the writing axis | Required | Nothing commits staged work after a successful mediation |
| `IUnitOfWorkBoundary` on the unit of work | Optional | No explicit begin or rollback hook runs |
| Same unit of work type on commands and queries | Recommended | Two types commit separately and `IUnitOfWork` resolves ambiguously |

The completion stage runs on every path, so the shipped commit handler gates on the outcome. A denial, a validation failure, a fault, and a cancellation all end without committing. A shortcut answer also does not commit, even though it reports success, because the main handler never ran and staged nothing. When the commit throws, the mediation fails with that exception, so a concurrency conflict reaches the caller instead of silently losing the write. The completion stage is not cancellable and passes `CancellationToken.None` to `CommitAsync`; apply a deadline inside the implementation when one is required.

When the store needs an explicit begin, implement `IUnitOfWorkBoundary` beside `IUnitOfWork`. LiteBus calls `BeginAsync` once per mediation after guards, validators, and shortcuts pass and before the first pre-handler runs, and calls `RollbackAsync` when the mediation began and did not succeed. EF Core needs no boundary, because `SaveChangesAsync` is the commit. Calling `UseUnitOfWork` twice on one builder with different types is a configuration error. Different types on the command and query builders are allowed, and each axis then commits its own.

## Record Domain Events on the Aggregate

Aggregates expose their facts through `IHasDomainEvents`, which carries events as plain objects so your application keeps its own event base type and mutation methods stay private:

```csharp
public interface IDomainEvent
{
    DateTimeOffset OccurredAtUtc { get; }
}

public sealed record OrderPlaced(Guid OrderId, DateTimeOffset OccurredAtUtc) : IDomainEvent;

public sealed class Order : IHasDomainEvents
{
    private readonly List<object> _domainEvents = [];

    public Order(Guid orderId)
    {
        OrderId = orderId;
        Status = "Draft";
    }

    public Guid OrderId { get; }
    public string Status { get; private set; }

    public IReadOnlyCollection<object> DomainEvents => _domainEvents;

    public void Place()
    {
        Status = "Placed";
        _domainEvents.Add(new OrderPlaced(OrderId, DateTimeOffset.UtcNow));
    }

    public void ClearDomainEvents() => _domainEvents.Clear();
}
```

A handler either collects the events by hand through `IDomainEventCollector` or lets a storage harvester collect them (see the harvesting section below). Collecting by hand is explicit and works for every store:

```csharp
public sealed class PlaceOrderHandler : ICommandHandler<PlaceOrder, Guid>
{
    private readonly IOrderRepository _orders;
    private readonly IDomainEventCollector _events;

    public PlaceOrderHandler(IOrderRepository orders, IDomainEventCollector events)
    {
        _orders = orders;
        _events = events;
    }

    public async Task<Guid> HandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        var order = new Order(Guid.NewGuid());
        order.Place();

        foreach (var domainEvent in order.DomainEvents)
        {
            _events.Collect(domainEvent);
        }

        order.ClearDomainEvents();
        await _orders.AddAsync(order, cancellationToken).ConfigureAwait(false);
        return order.OrderId;
    }
}
```

`IDomainEventCollector` is registered scoped by `StageCollectedEvents()`, so one instance is shared by every handler in the mediation. Draining is destructive: each collected event is returned once, so a retried mediation stages only what was collected after the previous drain.

## Stage Collected Events Before the Commit

Call `StageCollectedEvents()` on the outbox builder. It registers the scoped collector and a completion handler at `HandlerPriorities.Persistence` that drains the collector into `ITransactionalOutbox` when the mediation succeeded, ahead of the unit-of-work commit at `HandlerPriorities.UnitOfWork`. The staged rows therefore join the same transaction and commit or roll back with the aggregate. A failed mediation stages nothing.

Between harvest and stage, each domain event needs a decision: translate it, stage it unchanged, ignore it, or publish it in process. Declare decisions on the outbox builder:

```csharp
liteBus.AddOutbox(outbox => outbox
    .StageCollectedEvents()
    .TranslateDomainEvent<OrderPlaced>(
        static domainEvent => [new OrderSubmittedIntegrationEvent(domainEvent.OrderId)])
    .StageDomainEvent<OrderShipped>()
    .IgnoreDomainEvent<OrderTotalRecalculated>()
    .PublishDomainEventInProcess<OrderPlacedLocally>()
    .StageSubscribedDomainEvents()
    .RegisterTranslatorsFromAssembly(typeof(OrderPlaced).Assembly)
    .RequireDomainEventDecision());
```

`TranslateDomainEvent` maps one domain event to zero or more messages to stage. Use the translator-class overload with an `IDomainEventTranslator<TEvent>` implementation when the translation needs scoped services. `StageDomainEvent` stages an event unchanged, for an event whose domain shape is already the published contract. `IgnoreDomainEvent` drops an event consumed inside the mediation, such as by a post-handler, that must never be published. `PublishDomainEventInProcess` publishes through `IEventMediator` after the commit as a root mediation with a cause, instead of staging a row. `StageSubscribedDomainEvents` stages an event unchanged when the registry holds a subscribed main handler for it and no translator is registered. `RegisterTranslatorsFromAssembly` registers every concrete `IDomainEventTranslator<TEvent>` in an assembly and skips abstract classes and open generic definitions. Ignoring an event that a handler or projection subscribes to fails composition and names the event.

`RequireDomainEventDecision()` fails staging before the commit when a drained event has no registered decision, instead of publishing an internal event by accident. Analyzer LB1031 reports the same gap at build time: a concrete domain event with no decision, handler, projection, or translator while required decisions are on. When the composition root that calls `RequireDomainEventDecision()` lives in another assembly, set `litebus_require_domain_event_decision = true` in `.editorconfig` so the analyzer reports in the domain assembly. The runtime throw remains the guarantee. See [Roslyn Analyzers](../reference/analyzers.md).

## Harvest Events from Tracked Aggregates

Copying events from aggregates to the collector in every handler is repetitive and easy to forget. Storage harvesters do it automatically at staging time. `IDomainEventHarvester` is the replaceable port: `HarvestInto(IDomainEventCollector)` moves the domain events of the entities the unit of work tracks into the collector. The staging completion handler runs every registered harvester before it drains the collector, so harvested events stage with the same unit of work. Harvesters run only when the mediation completed with `MediationOutcome.Succeeded`.

Each storage adapter ships its harvester behind a builder method. Register it on the storage builder for your store:

| Store | Harvester registration | What it reads |
| --- | --- | --- |
| EF Core | `HarvestDomainEvents()` on the EF Core outbox storage builder | Change tracker entries in every state |
| Marten | `HarvestDomainEvents()` on the Marten outbox storage builder | Pending inserts, updates, and deletions with a document |

Aggregates that implement `IHasDomainEvents` are harvested by default once a harvester is registered, with no further configuration. The EF Core harvester reads tracked entities of the configured `DbContext`, so a loaded aggregate that raises an event without touching a mapped property still harvests. The Marten harvester reads the pending changes of the scoped document session. Deleting by predicate with `DeleteWhere` carries no document, so flows that delete by predicate collect their events on `IDomainEventCollector` by hand.

An aggregate base type with its own event storage configures accessors on the outbox builder instead of implementing the contract. A configured accessor wins over the `IHasDomainEvents` default for its aggregate type and applies to derived types. Registering the same aggregate type twice replaces the previous pair:

```csharp
liteBus.AddOutbox(outbox => outbox
    .StageCollectedEvents()
    .HarvestDomainEvents<Order>(
        order => order.PendingEvents,
        order => order.ClearPendingEvents()));
```

A harvester clears the events it moved from each entity, so harvesting twice in one unit of work stages each event once, and a child mediation that harvests first leaves nothing for its parent to harvest again. When commands run as a batch, every command shares one dispatch scope and one collector, so staged events commit with the single batch commit and roll back with it. No registration change is needed.

## Enlist the Outbox in the Same Transaction

Staging writes through `ITransactionalOutbox`, and the transactional writer must join the transaction your unit of work commits. Each store provides its own enlistment:

| Store | Enlistment |
| --- | --- |
| EF Core | The scoped `DbContext` transaction; `SaveChangesAsync` commits both |
| PostgreSQL without EF Core | `EnableAmbientTransactionProvider()` on the PostgreSQL storage builder |
| SQLite | `EnableAmbientTransactionProvider()` on the SQLite storage builder |
| Marten | `UseMartenTransactionalOutbox()`, which conflicts with the ambient provider |

In a handler, inject the transactional outbox for your context and enqueue before the commit boundary. The unit-of-work completion handler commits the staged rows with the aggregate changes:

```csharp
public sealed class OrderSubmitted
{
    public OrderSubmitted(Guid customerId, decimal totalAmount)
    {
        OrderId = Guid.NewGuid();
        CustomerId = customerId;
        TotalAmount = totalAmount;
    }

    public Guid OrderId { get; }
    public Guid CustomerId { get; }
    public decimal TotalAmount { get; }
}

public sealed record OrderSubmittedIntegrationEvent(Guid OrderId);

public sealed class PlaceOrderHandler : ICommandHandler<PlaceOrder, Guid>
{
    private readonly OrdersDbContext _dbContext;
    private readonly ITransactionalOutbox<OrdersDbContext> _outbox;

    public PlaceOrderHandler(OrdersDbContext dbContext, ITransactionalOutbox<OrdersDbContext> outbox)
    {
        _dbContext = dbContext;
        _outbox = outbox;
    }

    public async Task<Guid> HandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        var order = new OrderSubmitted(command.CustomerId, command.TotalAmount);
        _dbContext.Orders.Add(order);

        await _outbox.EnqueueAsync(
            OutboxEnqueueItem<OrderSubmittedIntegrationEvent>.From(
                new OrderSubmittedIntegrationEvent(order.OrderId)),
            cancellationToken).ConfigureAwait(false);

        return order.OrderId;
    }
}
```

Do not use the non-transactional `IOutbox` inside a handler that already holds an open transaction. It commits separately, which breaks the alignment this page exists to provide. For in-process reactions only, publish through `IEventMediator` after the commit instead of the outbox. See [Transactional Writes](../durable-messaging/transactional-writes.md).

## React After the Commit Without Losing the Reaction

Sending a buyer message inline inside the command transaction delays the money write until the mail provider responds, and a provider stall blocks the commit. Stage the consequence instead: the handler records it during its unit of work, a completion handler writes it to the outbox before the commit, and the outbox processor dispatches it after commit with retry and deduplication. Record consequences on the aggregate or in the execution context `Data` (see [Execution Context and Identity](execution-context.md)), and keep the staging handler ahead of the commit so the rows join the transaction.

After commit, the processor dispatches each event to its reaction, and the reaction performs the send. Keep reactions idempotent, because at-least-once dispatch can deliver twice. When a durable axis can redeliver the command itself, key each staged event with `WithIdempotency` so a retried mediation stages no duplicate.

Command handlers change state and publish domain events. Query handlers read state only: a query handler should not depend on the command mediator, publish events, or write through repositories. When retries or durability are used, event handlers stay idempotent.

## Next

- [Transactional Outbox](../durable-messaging/outbox.md) -- stage rows and run the processor that publishes them.
- [Transactional Writes](../durable-messaging/transactional-writes.md) -- the writer APIs and enlistment modes per store.
- [Entity Framework Core Storage](../integrations/storage/ef-core.md) -- register the EF Core harvester and transactional outbox.
- [Roslyn Analyzers](../reference/analyzers.md) -- LB1031 reports domain events with no outbox decision.
