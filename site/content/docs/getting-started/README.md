# Getting Started

This guide registers LiteBus and sends a command, a query, and an event. You install the provider packages, register the modules once, and send each message through its mediator. The examples use orders and payments so you can map each step to a workflow your service already owns.

Prerequisites: the .NET 10 or .NET 11 SDK and a console or web project. The runnable [Sample Application](sample-application.md) shows the same registration in a complete program.

## Why and When to Use

You use mediation when validation, authorization, or another pipeline step must run for every command, query, or event from one central place. Direct calls remain the right tool for private helpers inside one component.

You add durable messaging at the point where a command or event must survive a process restart or publish after a database commit. In-process mediation persists nothing, so treat durability as a separate registration step later in this guide.

## Install Packages

The core runtime works with any dependency injection container. An adapter package connects the runtime to Microsoft.Extensions.DependencyInjection or Autofac. Install the adapter package for each semantic module you use, and each adapter pulls in its module and the messaging core.

```bash
dotnet add package LiteBus.Commands.Extensions.Microsoft.DependencyInjection
dotnet add package LiteBus.Queries.Extensions.Microsoft.DependencyInjection
dotnet add package LiteBus.Events.Extensions.Microsoft.DependencyInjection
```

If you use every semantic module with Microsoft dependency injection, install the meta-package instead:

```bash
dotnet add package LiteBus.Extensions.Microsoft.DependencyInjection
```

For Autofac, install the matching adapter packages:

```bash
dotnet add package LiteBus.Commands.Extensions.Autofac
dotnet add package LiteBus.Queries.Extensions.Autofac
dotnet add package LiteBus.Events.Extensions.Autofac
```

Install only the modules for the message types your application sends. A read-only service needs the query module and can leave the command and event modules uninstalled.

| Required or optional | Failure mode if omitted |
| --- | --- |
| Microsoft DI or Autofac adapter | `AddLiteBus` is unavailable at startup. |
| Semantic module for each message type | Send and publish calls report no handler found. |
| Contract registration for durable types | Durable dispatch cannot resolve the contract. |
| Storage adapter for each durable axis | Envelopes have no store to persist in. |
| Dispatch adapter for each durable axis | Leased envelopes never execute or publish. |
| Processor enablement | Envelopes accumulate until a processor runs. |

## Register the Modules

Call `AddLiteBus` once at startup and add messaging first. Then add each semantic module you installed and scan your application assembly on the module that owns each handler type. Registration order across builder callbacks does not change dependency resolution, because the registry validates the completed module graph and builds dependencies before dependents.

`RegisterFromAssembly` records main handlers and pipeline contributors such as guards, validators, shortcuts, pre-handlers, context loaders, post-handlers, error handlers, and completion handlers, and registers handlers with scoped lifetime so a handler can receive scoped services from the dispatch scope. Prefer one semantic scan per assembly for handlers, and use a messaging scan for contracts and messaging-level roles. See [Commands](../mediation/commands.md), [Queries and Streaming](../mediation/queries.md), and [Events](../mediation/events.md).

<!-- snippet-source: samples/LiteBus.Sample/Documentation/ModuleRegistrationSnippet.cs#module-registration -->
```csharp
services.AddLiteBus(liteBus =>
{
    var applicationAssembly = typeof(ProcessPaymentCommand).Assembly;

    liteBus.AddMessaging(_ =>
    {
    });

    liteBus.AddCommands(commands => commands.RegisterFromAssembly(applicationAssembly));
    liteBus.AddQueries(queries => queries.RegisterFromAssembly(applicationAssembly));
    liteBus.AddEvents(events => events.RegisterFromAssembly(applicationAssembly));
});
```

Replace `ProcessPaymentCommand` with a type from your application assembly. The Autofac adapter packages expose the same `AddLiteBus` builder shape for a container builder.

### Log the Composition Summary

`LiteBusCompositionSummary` records what the host composed, including message counts per axis, open generic handler coverage, duplicate stage coverage, enforced declaration policies, composition check counts, relaxed safeguards, and cross-assembly handler name collisions. Resolve the summary after the host builds and log it once at startup:

```csharp
var summary = app.Services.GetRequiredService<LiteBusCompositionSummary>();
app.Logger.LogInformation("{Summary}", summary.ToString());
```

Resolving the summary during composition returns an empty summary, because modules fill it in while they build. The open generic line matters during development, because adding one handler file to a scanned assembly inserts a pipeline stage into every message that handler fits.

### Set the Clock and the Serializer

The messaging builder holds the clock and the payload serializer. `UseTimeProvider` overrides the clock with your `TimeProvider` instance for deterministic tests, and omitting the call uses `TimeProvider.System`. `UseSerializer<T>` and `UseSerializerInstance` select the `IMessageSerializer` for persisted payloads, and `UseSerializerOptions` sets JSON options for the default serializer. The default serializer is `SystemTextJsonMessageSerializer` with `JsonSerializerDefaults.Web`, which uses camel case property names.

State the serializer at composition when other systems read your durable payloads, because the choice defines the wire format of every stored envelope. The explicit form of the clock choice looks like this:

```csharp
liteBus.AddMessaging(messaging =>
{
    messaging.UseTimeProvider(TimeProvider.System);
});
```

## Send a Command

A command intends one state change, runs through exactly one main handler, and may return a result. The example places an order and returns the new order identifier. The validator runs before the handler, and a validator failure ends the mediation as invalid without running the handler.

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Mediation/OrderMediationSnippets.cs#order-command-and-handler -->
```csharp
public sealed record PlaceOrder(Guid CustomerId, decimal TotalAmount) : ICommand<Guid>;

public sealed class PlaceOrderValidator : ICommandValidator<PlaceOrder>
{
    public Task<Validity> ValidateAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        if (command.CustomerId == Guid.Empty)
            return Task.FromResult(Validity.Invalid("CustomerId is required.", nameof(command.CustomerId)));

        if (command.TotalAmount <= 0m)
            return Task.FromResult(Validity.Invalid("TotalAmount must be positive.", nameof(command.TotalAmount)));

        return Task.FromResult(Validity.Valid);
    }
}

public sealed class PlaceOrderHandler : ICommandHandler<PlaceOrder, Guid>
{
    private readonly IOrderGateway _orders;

    public PlaceOrderHandler(IOrderGateway orders) => _orders = orders;

    public async Task<Guid> HandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        var orderId = Guid.NewGuid();
        await _orders.CreateAsync(orderId, command.CustomerId, command.TotalAmount, cancellationToken).ConfigureAwait(false);
        return orderId;
    }
}
```

Inject `ICommandMediator` and call `SendAsync` to run the full pipeline and receive the result:

```csharp
public sealed class PlaceOrderEndpoint
{
    private readonly ICommandMediator _commands;

    public PlaceOrderEndpoint(ICommandMediator commands)
    {
        _commands = commands;
    }

    public async Task<Guid> PostAsync(PlaceOrder command, CancellationToken cancellationToken)
    {
        return await _commands.SendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
```

`SendAsync` throws `LiteBusMessageDeniedException` on a guard denial and `LiteBusMessageInvalidException` on validation failure. When your caller branches on the outcome, call `TrySendAsync` and read the mediation result instead of catching refusal exceptions. Faults throw from both forms. LiteBus mediation runs in the caller process and opens no database transaction, so wrap handler writes in your own unit of work when atomicity matters. See [Commands](../mediation/commands.md) and [Validation and Inbound Parsing](../mediation/validation.md).

## Read With a Query and Stream

A query reads state without changing it, runs through exactly one handler, and returns a result. A stream query yields one result at a time for a large read, such as every order for one customer.

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Mediation/OrderMediationSnippets.cs#order-query-and-stream -->
```csharp
public sealed record OrderSummary(Guid OrderId, decimal TotalAmount, string Status);

public sealed record GetOrderSummary(Guid OrderId) : IQuery<OrderSummary?>;

public sealed record StreamCustomerOrders(Guid CustomerId) : IStreamQuery<OrderSummary>;

public sealed class GetOrderSummaryHandler : IQueryHandler<GetOrderSummary, OrderSummary?>
{
    private readonly IOrderReadStore _readStore;

    public GetOrderSummaryHandler(IOrderReadStore readStore) => _readStore = readStore;

    public Task<OrderSummary?> HandleAsync(GetOrderSummary query, CancellationToken cancellationToken = default)
        => _readStore.FindAsync(query.OrderId, cancellationToken);
}

public sealed class StreamCustomerOrdersHandler : IStreamQueryHandler<StreamCustomerOrders, OrderSummary>
{
    private readonly IOrderReadStore _readStore;

    public StreamCustomerOrdersHandler(IOrderReadStore readStore) => _readStore = readStore;

    public async IAsyncEnumerable<OrderSummary> StreamAsync(
        StreamCustomerOrders query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var order in _readStore.StreamByCustomerAsync(query.CustomerId, cancellationToken).ConfigureAwait(false))
            yield return order;
    }
}
```

Call `QueryAsync` for one result and `StreamAsync` for a streamed read. The handler in the example returns `null` when the read store holds no order with the requested identifier:

```csharp
public sealed class OrderQueries
{
    private readonly IQueryMediator _queries;

    public OrderQueries(IQueryMediator queries)
    {
        _queries = queries;
    }

    public async Task<OrderSummary?> GetAsync(Guid orderId, CancellationToken cancellationToken)
    {
        return await _queries.QueryAsync(new GetOrderSummary(orderId), cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<List<OrderSummary>> ListAsync(Guid customerId, CancellationToken cancellationToken)
    {
        var results = new List<OrderSummary>();
        await foreach (var order in _queries.StreamAsync(new StreamCustomerOrders(customerId), cancellationToken: cancellationToken))
        {
            results.Add(order);
        }

        return results;
    }
}
```

Enumerate a stream once, because a second enumeration throws. See [Queries and Streaming](../mediation/queries.md).

## Publish an Event

An event reports a fact that already happened and reaches zero or more handlers. Event types need no LiteBus interface, so a domain record can stay free of mediator references. Publish with `IEventMediator.PublishAsync` after the fact occurs:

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

```csharp
public sealed class ShipmentPublisher
{
    private readonly IEventMediator _events;

    public ShipmentPublisher(IEventMediator events)
    {
        _events = events;
    }

    public async Task PublishAsync(OrderShipped shipped, CancellationToken cancellationToken)
    {
        await _events.PublishAsync(shipped, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
```

Publishing completes without error when no handler is registered, unless you set `ThrowIfNoHandlerFound` on the event mediation settings. A guard denial or validation failure in an event handler reaches the publisher as an exception, because an event produces no result value for a refusal. See [Events](../mediation/events.md).

## Add Durable Messaging

Register storage, dispatch, contracts, and a processor inside the nested inbox and outbox builders. The example uses in-memory storage and in-process dispatch so the composition runs without external infrastructure:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Policies/OrderPolicyAndDurableSnippets.cs#durable-inbox-outbox-quickstart -->
```csharp
public sealed record ProcessOrderRefund(Guid OrderId, decimal Amount, string Reason) : ICommand;

public static class DurableQuickstartRegistration
{
    public static void ConfigureDurable(ILiteBusBuilder liteBus)
    {
        liteBus.AddMessaging(_ => { });

        liteBus.AddInbox(inbox =>
        {
            inbox.Contracts.Register<ProcessOrderRefund>("orders.commands.process-refund", 1);
            inbox.UseInMemoryStorage();
            inbox.UseInProcessDispatch();
            inbox.EnableInboxProcessor();
        });

        liteBus.AddOutbox(outbox =>
        {
            outbox.Contracts.Register<OrderShipped>("orders.events.shipped", 1);
            outbox.UseInMemoryStorage();
            outbox.UseInProcessDispatch();
            outbox.EnableOutboxProcessor();
        });
    }

    public static Task<InboxReceipt<ProcessOrderRefund>> DeferRefundAsync(
        IInbox inbox,
        Guid orderId,
        decimal amount,
        string reason,
        CancellationToken cancellationToken)
    {
        return inbox.AcceptAsync(
            InboxAcceptItem<ProcessOrderRefund>.From(
                new ProcessOrderRefund(orderId, amount, reason),
                InboxAcceptMetadata.Immediate with
                {
                    Idempotency = new Idempotency.Keyed($"refund:{orderId}")
                }),
            cancellationToken);
    }
}
```

`IInbox.AcceptAsync` stores the command and returns a receipt, and the inbox processor later runs the command handler under a lease. Record events for later publication with `IOutbox.EnqueueAsync`, and the outbox processor publishes each envelope after the surrounding commit:

```csharp
public sealed class ShipmentRecorder
{
    private readonly IOutbox _outbox;

    public ShipmentRecorder(IOutbox outbox)
    {
        _outbox = outbox;
    }

    public async Task RecordAsync(OrderShipped shipped, CancellationToken cancellationToken)
    {
        await _outbox.EnqueueAsync(shipped, cancellationToken).ConfigureAwait(false);
    }
}
```

When an event must commit together with domain rows, use the transactional outbox writer for your stack instead of publishing in-process. See [Durable Messaging](../durable-messaging/README.md), [Durable Inbox](../durable-messaging/inbox.md), [Transactional Outbox](../durable-messaging/outbox.md), and [Transactional Writes](../durable-messaging/transactional-writes.md).

You have installed the adapters, registered the modules, and sent a command, a query, a stream, and an event, then added durable acceptance and publication. Startup tasks, background processors, and diagnostic probes register through the host manifest described in [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md).

## Next

- [Sample Application](sample-application.md) to run a complete program with the same registration shape
- [LiteBus Cheat Sheet](cheat-sheet.md) to keep the mediator calls on one page
- [The Handler Pipeline](../mediation/pipeline.md) to learn stage order and mediation outcomes
- [Durable Messaging Walkthrough](../durable-messaging/walkthrough.md) to add inbox and outbox persistence step by step
