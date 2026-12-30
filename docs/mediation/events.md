# Events

An event announces that something already happened and returns no result. Publish it after the fact is committed and let zero, one, or many handlers react to it.

Prerequisites: [Core Mediation](README.md), and [Commands](commands.md) if publishing from a command handler is new to you.

## Why and When to Use

An event decouples the publisher from every reaction: the publishing code records a fact, and subscribers such as projections, notifications, and audit followers respond without the publisher depending on any of them. You add a subscriber by registering a handler, with no change at the publish call. Choose an event when the action reports a committed fact and each reaction owns one job.

Do not use an event when:

- One handler must own the change and the caller awaits the outcome. Use a command instead.
- A reaction must survive a process stop or run after a transaction commits in another process. Store the fact through the [Transactional Outbox](../durable-messaging/outbox.md) instead.
- Steps must run in a defined sequence with state across facts, time, or processes. Use a [Saga](../durable-messaging/sagas.md) instead of chaining events from handler to handler.

## Define an Event

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Mediation/OrderMediationSnippets.cs#order-event-and-handlers -->
```csharp
public sealed record OrderShipped(Guid OrderId, string Carrier, string TrackingNumber);

public sealed class RecordShipmentNotification : IEventHandler<OrderShipped>
{
    private readonly IShipmentNotifier _notifier;

    public RecordShipmentNotification(IShipmentNotifier notifier) => _notifier = notifier;

    public Task HandleAsync(OrderShipped @event, CancellationToken cancellationToken = default)
        => _notifier.SendTrackingEmailAsync(@event.OrderId, @event.TrackingNumber, cancellationToken);
}

public sealed class ReleaseRefundedInventory
    : IEventHandler<OrderRefundSucceeded>, IEventHandler<OrderRefundSettledManually>
{
    private readonly IInventoryReservations _inventory;

    public ReleaseRefundedInventory(IInventoryReservations inventory) => _inventory = inventory;

    public Task HandleAsync(OrderRefundSucceeded @event, CancellationToken cancellationToken = default)
        => _inventory.ReleaseAsync(@event.OrderId, cancellationToken);

    public Task HandleAsync(OrderRefundSettledManually @event, CancellationToken cancellationToken = default)
        => _inventory.ReleaseAsync(@event.OrderId, cancellationToken);
}
```

An event can be a marked type or a plain object. `OrderShipped` in the snippet is a plain record with no LiteBus reference: implement the `IEvent` marker when the type lives in your application layer and you want it labeled as an event, and skip the marker for domain models. Publish a plain object through the generic `PublishAsync<TEvent>` overload. The pipeline roles accept plain events too: guards, validators, shortcuts, pre-handlers, post-handlers, error handlers, and completion handlers all constrain `TEvent` to `notnull`, so an unmarked domain event runs through the same full pipeline.

Two rules define an event: it can have zero, one, or many handlers, and it returns nothing. Publishing an event with no handlers succeeds by default, and publishing code never depends on which handlers listen. Name events in the past tense because they describe facts, such as `OrderShipped`. Register handlers through `AddEvents` and the event module builder, with `Register` or `RegisterFromAssembly`.

## Handle an Event

A handler reacts to an event with one responsibility. `RecordShipmentNotification` sends the tracking email when `OrderShipped` publishes; add a handler for each further reaction rather than growing one handler. Keep handlers idempotent whenever an event can arrive more than once, as stored outbox events can.

### One Handler for Several Events

One class can implement several closed handler contracts when one reaction answers more than one event. `ReleaseRefundedInventory` in the snippet handles `OrderRefundSucceeded` and `OrderRefundSettledManually`, and both paths release the same inventory reservation. Registration records one main handler per closed contract, and the mediator calls each contract through the registration that names it, including when the event is published as `IEvent` or through a base-typed reference. The class needs no untyped entry point.

## Publish an Event in Process

Inject `IEventMediator` and call `PublishAsync`. An in-memory publish runs every handler in the same call before `PublishAsync` returns, so a slow or failing subscriber delays or fails the publish. A guard denial or validation failure reaches the publisher as an exception, because an event produces no result for a refusal mapper to return. See [The Handler Pipeline](pipeline.md) for the stages each handler runs.

```csharp
public sealed class OrderShipmentPublisher
{
    private readonly IEventMediator _events;

    public OrderShipmentPublisher(IEventMediator events) => _events = events;

    public Task PublishShipmentAsync(Guid orderId, string carrier, string trackingNumber, CancellationToken cancellationToken)
        => _events.PublishAsync(new OrderShipped(orderId, carrier, trackingNumber), cancellationToken: cancellationToken);

    public async Task PublishRequiredShipmentAsync(Guid orderId, string carrier, string trackingNumber, CancellationToken cancellationToken)
    {
        var settings = new EventMediationSettings { ThrowIfNoHandlerFound = true };

        await _events.PublishAsync(new OrderShipped(orderId, carrier, trackingNumber), settings, cancellationToken);
    }
}
```

### Publish With No Subscribers

Publishing with zero handlers succeeds by default: `EventMediationSettings.ThrowIfNoHandlerFound` defaults to `false`, so an event with no subscribers completes the publish. Set `ThrowIfNoHandlerFound` to `true` for a publish that must have at least one subscriber; the publish then fails with `NoHandlerFoundException`, as `PublishRequiredShipmentAsync` shows. Leave the default `false` when a publish with no subscribers is acceptable.

Set `AutoRegisterUnregisteredMessageTypes` to `true` to register a plain unregistered event type in the message registry on first publish. The default is `false`, and the setting is independent of `ThrowIfNoHandlerFound`: it controls registration, not whether a subscriberless publish fails. It is not a substitute for assembly registration, because registered handlers, pipeline roles, and metadata still come from `RegisterFromAssembly` or explicit `Register` calls.

## Control Handler Order and Concurrency

Handlers group by their `[HandlerPriority]` value, lowest first, and handlers at the same priority form one group. `EventExecutionSettings` decides how groups run against each other and how handlers inside one group run; both default to `ConcurrencyMode.Sequential`:

```csharp
public static class OrderShipmentFaultIsolation
{
    public static Task PublishWithIsolatedFaultsAsync(
        IEventMediator events,
        Guid orderId,
        string carrier,
        string trackingNumber,
        CancellationToken cancellationToken)
    {
        var settings = new EventMediationSettings
        {
            Execution = new EventExecutionSettings
            {
                PriorityGroupsConcurrencyMode = ConcurrencyMode.Sequential,
                HandlersWithinSamePriorityConcurrencyMode = ConcurrencyMode.Parallel,
                FaultMode = HandlerFaultMode.ContinueAndAggregate,
            },
        };

        return events.PublishAsync(new OrderShipped(orderId, carrier, trackingNumber), settings, cancellationToken);
    }
}
```

Sequential groups with parallel handlers form ordered phases: handlers in one phase fan out, the phase finishes, and the next phase begins. When groups run in parallel, priority only groups handlers, and a later group can finish before an earlier one. See [Routing, Filtering, and Generic Handlers](routing-and-dispatch.md) for handler selection and priority.

`HandlerFaultMode` decides fault isolation and applies to sequential and parallel execution alike, so isolating faults never forces parallel handlers. That matters when handlers share a resource that is not thread-safe, such as an ORM session: those handlers stay sequential, and `ContinueAndAggregate` still runs every handler instead of skipping the subscribers behind the first failure. The default is `HandlerFaultMode.PropagateFirst`:

| Fault mode | Within one group | Across sequential groups |
| --- | --- | --- |
| `PropagateFirst` | First fault stops the group | Later groups do not run after a group fault |
| `ContinueAndAggregate` | Every handler runs; faults aggregate into one exception | Later groups do not run after a group fault |

With parallel handlers in a group under `PropagateFirst`, one fault is reported after the started siblings settle. With parallel groups, the fault mode decides how group faults are collected. Neither mode cancels sibling work: cancellation stays cooperative through the token you pass to `PublishAsync`, and cancelling that token stops a sequential group. An `OperationCanceledException` a handler raises while that token is not cancelled, such as an HTTP client timeout, is that handler failure; under `ContinueAndAggregate` the handlers after it still run. When every collected failure comes from cancellation, the publish rethrows `OperationCanceledException` instead of aggregating, while mixed cancellation and faults still aggregate into one exception.

`Routing` decides which registered handlers join one publish. `EventRoutingSettings.Tags` keeps handlers with a matching tag, and handlers without tags always run. Add a handler predicate for filtering beyond tags; see [Routing, Filtering, and Generic Handlers](routing-and-dispatch.md).

## Do Not Chain Events Into a Workflow

Avoid deep chains in which each handler publishes the next event. The sequence hides inside the handlers: order, retries, and the current step of the workflow stay invisible to the publisher and hard to observe or resume. Model multi-step workflows explicitly instead:

- Use a [Saga](../durable-messaging/sagas.md) when steps must run in a defined sequence across facts, time, or processes. The saga owns the sequence and the workflow state.
- Use the [Transactional Outbox](../durable-messaging/outbox.md) when a reaction must commit with the fact or survive a process stop. The event is stored with the transaction and published after commit, with at-least-once delivery, so handlers stay idempotent.
- Keep the in-process publish for reactions the publisher can wait for. When a notification or projection must not delay or fail the caller, move that reaction behind the outbox.

See [Unit of Work and Domain Events](unit-of-work-and-domain-events.md) for collecting domain events inside a command and draining them to the outbox after the handler succeeds.

## Next

- [The Handler Pipeline](pipeline.md): the stages every event handler runs.
- [Transactional Outbox](../durable-messaging/outbox.md): publish reliably after commit.
- [Sagas](../durable-messaging/sagas.md): coordinate multi-step workflows explicitly.
