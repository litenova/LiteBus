# Durable Messaging Walkthrough

This walkthrough accepts a refund command into the inbox, stages an order event in the outbox, and runs both processors to completion. It then forces a handler failure, inspects the dead-lettered row, and replays it.

Prerequisites: [Durable Messaging](README.md) for path selection and delivery rules, and [Commands](../mediation/commands.md) for command and handler types.

## Register the Inbox and Outbox

Define the refund command, the submitted-order event, and a minimal order type for this walkthrough:

```csharp
public sealed record RefundOrder(Guid OrderId, decimal Amount, string Reason) : ICommand;

public sealed record OrderSubmitted
{
    public required Guid OrderId { get; init; }
}

public sealed record OrderShipped(Guid OrderId, string Carrier, string TrackingNumber);

public sealed record Order(Guid Id);
```

Compose the host with the commands and events modules that register your handlers, then register both durable axes with the compiled registration from the samples project. The registration adds a messaging module, an inbox module with in-memory storage and in-process dispatch, and an outbox module with the same adapters, and it enables both processor loops.

```csharp
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddCommands(commands =>
        commands.RegisterFromAssembly(typeof(RefundOrder).Assembly));
    liteBus.AddEvents(events =>
        events.RegisterFromAssembly(typeof(OrderSubmitted).Assembly));
    DurableQuickstartRegistration.ConfigureDurable(liteBus);
});

var host = builder.Build();
```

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

Four registrations make each durable path work. The walkthrough uses in-memory storage, which keeps rows in one process and fits a local run or a test. A service that must survive a restart swaps in a database-backed store, and a service that must execute on another host swaps in-process dispatch for a broker dispatcher.

| Registration | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Contract per stored type | Required | Accept and enqueue cannot resolve name and version |
| Storage adapter | Required | Composition fails with no store for the module |
| Dispatcher | Required with the processor | Processor enablement fails at build |
| Processor loop | Optional | Rows accumulate until a pass runs |

For the failure step later in this walkthrough, shorten retries inside the same `AddInbox` call with `UseProcessorOptions(new InboxProcessorOptions { Retry = new RetryOptions { MaxAttempts = 2, InitialDelay = TimeSpan.Zero, MaxDelay = TimeSpan.Zero, UseJitter = false } })` so two processor passes move a failing row to the dead-letter state without waiting on backoff delays.

## Accept a Refund Command

Accept the refund through the compiled helper from the registration sample. The helper keys idempotency on the order identifier, so a repeated call for the same order resolves to the stored row instead of writing a second one.

```csharp
Guid orderId = Guid.NewGuid();
var inbox = host.Services.GetRequiredService<IInbox>();

var receipt = await DurableQuickstartRegistration.DeferRefundAsync(
    inbox,
    orderId,
    49.00m,
    "Customer returned the item",
    CancellationToken.None).ConfigureAwait(false);

Console.WriteLine($"Accepted {receipt.Id} as {receipt.Outcome}.");
```

The receipt confirms storage in the `Pending` state. The refund handler has not run yet, and the receipt carries no refund result.

## Stage an Order Event in the Transaction

Tell the order subsystem that the order was submitted by staging the event through an `ITransactionalOutbox<OrdersDbContext>` inside the same unit of work as the domain change. A rollback writes neither the domain change nor the staged row, and a commit keeps both for the outbox processor. `OrdersDbContext` comes from your EF Core setup in [ASP.NET Core, EF Core, and Transactional Outbox](../getting-started/aspnetcore-efcore-outbox.md).

<!-- snippet-source: samples/LiteBus.Samples.Documentation/OutboxEnqueueSnippet.cs#efcore-outbox-enqueue -->
```csharp
await transactionalOutbox.EnqueueAsync(
    new OrderSubmitted { OrderId = order.Id },
    cancellationToken).ConfigureAwait(false);
```

Stage the event from the refund handler after the gateway refund succeeds, with `transactionalOutbox` injected for your context and `order` loaded inside the handler. The enqueue returns after the row stages inside the transaction; publication happens later when the outbox processor leases the row.

## Handle the Refund and Run Processor Passes

The refund handler calls a payment gateway, stages the order event, and records the refunded order identifier in a list that stands in for your payment store. Register `RefundGateway`, the two lists, and the transactional outbox writer in dependency injection so the handler and this walkthrough resolve the same gateway instance and share the `FailRefunds` switch.

```csharp
public interface IRefundGateway
{
    Task RefundAsync(Guid orderId, decimal amount, CancellationToken cancellationToken);
}

public sealed class RefundGateway : IRefundGateway
{
    public bool FailRefunds { get; set; }

    public Task RefundAsync(Guid orderId, decimal amount, CancellationToken cancellationToken)
    {
        if (FailRefunds)
        {
            throw new InvalidOperationException("Payment gateway unavailable.");
        }

        return Task.CompletedTask;
    }
}

public sealed class RefundOrderHandler : ICommandHandler<RefundOrder>
{
    private readonly IRefundGateway _gateway;
    private readonly ITransactionalOutbox<OrdersDbContext> _outbox;
    private readonly List<Guid> _refundedOrderIds;

    public RefundOrderHandler(
        IRefundGateway gateway,
        ITransactionalOutbox<OrdersDbContext> outbox,
        List<Guid> refundedOrderIds)
    {
        _gateway = gateway;
        _outbox = outbox;
        _refundedOrderIds = refundedOrderIds;
    }

    public async Task HandleAsync(RefundOrder command, CancellationToken cancellationToken = default)
    {
        await _gateway.RefundAsync(command.OrderId, command.Amount, cancellationToken).ConfigureAwait(false);

        var transactionalOutbox = _outbox;
        var order = new Order(command.OrderId);

        await transactionalOutbox.EnqueueAsync(
            new OrderSubmitted { OrderId = order.Id },
            cancellationToken).ConfigureAwait(false);

        _refundedOrderIds.Add(command.OrderId);
    }
}

public sealed class OrderSubmittedHandler : IEventHandler<OrderSubmitted>
{
    private readonly List<Guid> _submittedOrderIds;

    public OrderSubmittedHandler(List<Guid> submittedOrderIds) => _submittedOrderIds = submittedOrderIds;

    public Task HandleAsync(OrderSubmitted message, CancellationToken cancellationToken = default)
    {
        _submittedOrderIds.Add(message.OrderId);
        return Task.CompletedTask;
    }
}
```

In a running host, `EnableInboxProcessor` and `EnableOutboxProcessor` lease and dispatch on a poll interval. Run one pass of each processor directly so the walkthrough stays deterministic:

```csharp
var inboxProcessor = host.Services.GetRequiredService<IInboxProcessor>();
var inboxPass = await inboxProcessor.ProcessPendingAsync(CancellationToken.None).ConfigureAwait(false);
Console.WriteLine($"Inbox pass leased {inboxPass.LeasedCount}, succeeded {inboxPass.SucceededCount}.");

var outboxProcessor = host.Services.GetRequiredService<IOutboxProcessor>();
var outboxPass = await outboxProcessor.ProcessPendingAsync(CancellationToken.None).ConfigureAwait(false);
Console.WriteLine($"Outbox pass leased {outboxPass.LeasedCount}, succeeded {outboxPass.SucceededCount}.");
```

In-process dispatch deserializes each leased envelope and runs the handler as a root mediation, so the refund handler and the order-submitted handler run inside these passes and the inbox row reaches `Completed`.

## Inspect the Stored Row

Read the accepted row back through `IInboxManager`. The envelope carries the status, attempt count, lease owner and generation, and the last error for operator review.

```csharp
var inboxManager = host.Services.GetRequiredService<IInboxManager>();

var stored = await inboxManager.GetMessageAsync(receipt.Id, CancellationToken.None).ConfigureAwait(false);

Console.WriteLine($"Row {stored?.Id} is {stored?.Status} after {stored?.AttemptCount} attempt(s).");
```

`IInboxManager` also pages matching rows with `QueryAsync`, reports `GetStatusCountsAsync`, and purges rows with `PurgeAsync`. See [Management Endpoints and Message States](../operations/management-endpoints.md) for the HTTP operator surface over the same manager APIs.

## Force a Failure and Inspect the Dead Letter

Turn on the gateway failure switch and accept another refund. Each processor pass records a failed attempt, and the row moves to `DeadLettered` when the attempt count reaches the configured `MaxAttempts` value of 2.

```csharp
var gateway = host.Services.GetRequiredService<RefundGateway>();
gateway.FailRefunds = true;

Guid failingOrderId = Guid.NewGuid();

var failingReceipt = await DurableQuickstartRegistration.DeferRefundAsync(
    inbox,
    failingOrderId,
    49.00m,
    "Customer returned the item",
    CancellationToken.None).ConfigureAwait(false);

for (var attempt = 1; attempt <= 2; attempt++)
{
    var failedPass = await inboxProcessor.ProcessPendingAsync(CancellationToken.None).ConfigureAwait(false);
    Console.WriteLine($"Pass {attempt} leased {failedPass.LeasedCount}, failed {failedPass.FailedCount}, dead-lettered {failedPass.DeadLetteredCount}.");
}

var deadLetter = await inboxManager.GetMessageAsync(failingReceipt.Id, CancellationToken.None).ConfigureAwait(false);

Console.WriteLine($"Row {deadLetter?.Id} is {deadLetter?.Status} after {deadLetter?.AttemptCount} attempt(s). Last error: {deadLetter?.LastError}");
```

The dead-lettered row stays in the store with its payload, attempt history, and last error until an operator replays or purges it. Fix the cause before replay, because replaying against a still-failing gateway dead-letters the row again.

## Replay the Dead Letter

Turn the gateway switch off, requeue the row by identifier, and run another pass. `RequeueAsync` returns the row to `Pending` without rewriting the payload, and the result reports how many requested identifiers were actually requeued.

```csharp
gateway.FailRefunds = false;

var replay = await inboxManager.RequeueAsync([failingReceipt.Id], CancellationToken.None).ConfigureAwait(false);

Console.WriteLine($"Requested {replay.Requested}, requeued {replay.Requeued}.");

var replayPass = await inboxProcessor.ProcessPendingAsync(CancellationToken.None).ConfigureAwait(false);

var replayed = await inboxManager.GetMessageAsync(failingReceipt.Id, CancellationToken.None).ConfigureAwait(false);

Console.WriteLine($"Replay pass succeeded {replayPass.SucceededCount}; row is {replayed?.Status}.");
```

Keep the refund handler idempotent for this replay path. A worker can stop after the gateway refund succeeds and before the processor persists the completed state, so the next lease runs the handler again; key the real gateway call on the order identifier so the repeat run converges on one refund.

## Next

- [Durable Inbox](inbox.md) -- tune acceptance metadata, leases, retries, and cleanup.
- [Transactional Outbox](outbox.md) -- stage events with domain changes and publish them reliably.
- [Transactional Writes](transactional-writes.md) -- choose plain and transactional writers per axis.
- [Management Endpoints and Message States](../operations/management-endpoints.md) -- inspect and replay rows over HTTP.
