# Ordering and Paged Fan-Out

Durable messaging delivers messages at least once under leases, and it does not promise ordered execution. This page names the property behind each ordering behavior, and shows the paged pattern for large fan-outs.

Prerequisites: [Durable Inbox](inbox.md) and [Transactional Outbox](outbox.md).

## Why and When to Use

Handlers often assume that the second payment event for an order runs after the first, or that a broker publish for order creation reaches a consumer before the publish for shipment. Lease-based delivery breaks that assumption under retries, reclaimed leases, and parallel workers, so a handler that depends on arrival order corrupts state in ways a retry then repeats. This page states what holds, what fails, and what the application builds itself.

Read this page before you tune processors for a throughput problem and before you design a handler that reads prior state written by an earlier message. Use a saga when state transitions must serialize per workflow instance. Use paged fan-out when one reaction touches many rows. Neither pattern gives you a global order across workers, tenants, or brokers.

## What Holds and What Does Not

| Guarantee | Mechanism | Limits |
| --- | --- | --- |
| Lease candidates claimed oldest first in one pass | Store lease query orders by creation time, bounded by `BatchSize` | Two passes or two workers race. Retries interleave. |
| Dispatch starts follow lease order | `DispatcherConcurrency` workers, default `1` | Above `1`, completions interleave. A slow first message finishes late. |
| One tenant leased by one processor instance | `ProcessorOptions.TenantId` on the lease request | Lease isolation per tenant. No order between tenants. |
| Same-saga dispatches serialize per host | `SagaProcessorHook` per-correlation gate | One process only. Different correlations run in parallel. |
| Concurrent saga saves detected, never merged | `ISagaStore` optimistic version check | The loser throws `SagaConcurrencyException`. Dirty saves never retry. |
| Saga completion survives a version race | Completion retry, up to 3 attempts | Reloads and re-completes. Already completed counts as success. |
| Redelivery of the last saga message skipped | `LastAppliedMessageId` marker on the saga row | Older redelivery runs again. Marker matches one message only. |
| Resubmitted accept returns the stored row | `IdempotencyKey` with `ReturnExisting` mode | Distinct keys for one intent still create two rows. |
| Differing resubmission throws in strict mode | `IdempotencyConflictMode.Strict` field comparison | Any compared field differs, the store throws. |
| In-process event handlers run in a defined sequence | `EventExecutionSettings`, sequential by default | Parallel settings remove the sequence. Durable dispatch leases each message apart. |
| Retries become due after their delay | `RetryOptions` delay written to `VisibleAfter` | Visibility is per row. Retries never order against other rows. |
| Global cross-worker order | Nothing provides it | Never assume FIFO across passes, workers, tenants, or instances. |
| Broker-native order from LiteBus dispatch | Outbox dispatch sets `MessageGroupId` and `DeduplicationKey` for SQS `.fifo` queues | No dispatcher option selects Kafka partitions or Service Bus sessions; inbox dispatch sets neither field, and AMQP, Kafka, Service Bus, and in-memory publishers ignore both fields. |

Resubmission deduplication happens at accept time and says nothing about execution order. Two rows with distinct keys execute in lease order at best, and a retry of the first can finish after the second. Make consumers idempotent because at-least-once redelivery duplicates work by design.

## Keep Dispatch Starts in Lease Order

One pass leases up to `BatchSize` due rows (default `20`) and dispatches through at most `DispatcherConcurrency` workers (default `1`). When a downstream consumer is sensitive to arrival order within one pass, keep concurrency at `1`:

```csharp
outbox.UseProcessorOptions(new OutboxProcessorOptions
{
    BatchSize = 100,
    DispatcherConcurrency = 1,
    LeaseDuration = TimeSpan.FromMinutes(2)
});
```

That setting serializes dispatch starts within one pass. Completion order still varies with retries, reclaimed leases, and additional processor instances. The inbox processor exposes the same options through `InboxProcessorOptions` on `UseProcessorOptions`.

Setting `ProcessorOptions.TenantId` restricts one processor instance to one tenant partition. Use it to isolate a noisy tenant or to pin a tenant to a serial processor with `DispatcherConcurrency = 1`. It does not order tenants relative to each other, and rows for a tenant with no matching processor stay invisible until a processor leases that partition. Every tenant needs a processor that leases it.

When strict per-key order matters across workers, partition the work before LiteBus. Run one tenant per processor, serialize state updates on the saga correlation for one workflow instance, or keep one ordered consumer per broker partition, FIFO group, or session. LiteBus records whatever arrives as unordered pending rows.

## Saga Serialization Is Per Correlation and Per Host

The `SagaProcessorHook` gate serializes only dispatches that share tenant, saga definition, and correlation identifier, and only within one host process. Handlers keyed by `SagaCorrelation` see serial state transitions per instance on that host. Across hosts, correctness comes from `ISagaStore` version checks: concurrent saves throw `SagaConcurrencyException`, and completion reloads and retries up to 3 attempts. Different correlations never block each other. See [Sagas](sagas.md) for registration, correlation, and the duplicate-suppression limits.

## Brokers Order Nothing by Default

LiteBus transport dispatch maps an envelope to a destination and a route, then publishes. For outbox dispatch, the route resolves from the tenant strategy, then `ResolveRoute`, then the outbox topic, then the contract name. `TransportPublishRequest` carries `MessageGroupId` and `DeduplicationKey`, and `TransportOutboxDispatcher` populates them on every publish: `MessageGroupId` is the envelope tenant identifier (or the contract name when unscoped), and `DeduplicationKey` is the envelope idempotency key (or the message identifier when unset). `SqsMessageMapper` forwards both fields to `.fifo` queues only; standard SQS queues reject them. `TransportInboxDispatcher` sets neither field, no dispatcher option selects a Kafka partition or a Service Bus session, and the AMQP, Kafka, Azure Service Bus, and in-memory publishers ignore `MessageGroupId` and `DeduplicationKey`.

Ingress accepts into `IInbox.AcceptAsync` concurrently. `TransportConsumerOptions.MaxInFlightMessages` defaults to `32`, and brokers that support batch receive or concurrent calls add their own limits on top. A deployment that needs broker-ordered intake configures broker-side ordering in its own topology and keeps consumer concurrency at `1` per ordered unit. With `DispatcherConcurrency` above `1`, broker arrival order already differs from lease order, so broker order alone never repairs publish order.

## Page Large Fan-Outs One Message at a Time

A fan-out that pages every row inside one reaction holds the pipeline for the whole set. In the command case it also holds a transaction. Process one page per durable message instead. An inbox command carries the fan-out identifier and a cursor. Each dispatch handles a bounded page and accepts the next page. Every page is a separately leased message, so while a lease is valid a second instance skips the page instead of executing it, and a crashed page retries without redoing completed pages.

Make the fan-out unit a command. The handler pages rows, sends the per-row work through the mediator, and accepts the next page when the store returns a next cursor:

```csharp
public sealed record NotifyBuyersOfWarehouseClosureCommand(Guid WarehouseId, string? Cursor) : ICommand;

public sealed class NotifyBuyersOfWarehouseClosureCommandHandler : ICommandHandler<NotifyBuyersOfWarehouseClosureCommand>
{
    private const int PageSize = 100;

    private readonly IOrderStore _orders;
    private readonly ICommandMediator _commands;
    private readonly IInbox _inbox;

    public NotifyBuyersOfWarehouseClosureCommandHandler(IOrderStore orders, ICommandMediator commands, IInbox inbox)
    {
        _orders = orders;
        _commands = commands;
        _inbox = inbox;
    }

    public async Task HandleAsync(NotifyBuyersOfWarehouseClosureCommand command, CancellationToken cancellationToken = default)
    {
        var page = await _orders.ListConfirmedAsync(command.WarehouseId, command.Cursor, PageSize, cancellationToken).ConfigureAwait(false);

        foreach (var order in page.Orders)
        {
            await _commands.SendAsync(new NotifyBuyerOfWarehouseClosureCommand(order.Id), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (page.NextCursor is null)
        {
            return;
        }

        await _inbox.AcceptAsync(
            InboxAcceptItem<NotifyBuyersOfWarehouseClosureCommand>.WithIdempotency(
                new NotifyBuyersOfWarehouseClosureCommand(command.WarehouseId, page.NextCursor),
                $"fanout:{command.WarehouseId}:{page.NextCursor}"),
            cancellationToken).ConfigureAwait(false);
    }
}
```

`IOrderStore` is application-owned. `ListConfirmedAsync` pages confirmed orders from the cursor and returns the next cursor, with keyset pagination over a stable key so rows inserted mid-fan-out do not shift a page boundary. The inbox lease fences the page against a second worker. Key each next-page accept on the fan-out identifier and cursor with `WithIdempotency`, so a retried page dispatch accepts no duplicate next page.

When each row of work must itself survive a crash, accept one inbox command per row instead of sending through the mediator. Per-row accepts are separately leased and retried messages. A mediator send inside the page handler fails with the page. For event-shaped fan-out, the outbox counterpart follows the same pattern with `OutboxEnqueueItem<TEvent>.WithIdempotency`, plus delayed visibility between pages when the fan-out needs a pause.

A null next cursor ends the fan-out. The handler returns without accepting another page. A page that always throws exhausts the inbox retry schedule and dead-letters. Later pages never accept, so a poison page stops the fan-out where an operator can see it. Requeue the dead-lettered page to resume from its cursor. Keep pages small enough that one page redelivers cheaply, and keep per-row work idempotent because at-least-once dispatch can run a page twice.

The cursor encodes progress, but nothing outside the handler reads it. When operators need to watch a fan-out, correlate every page accept with `WithCorrelation` under the fan-out identifier, and keep saga state for that correlation recording the last completed cursor. The saga row exists for observability only. The next-page accept stays the driver, so a lost saga write delays no page. LiteBus ships no packaged page-handler contract. Cursor encoding, termination, and completion signaling stay application-owned.

## Fan Out from a Recurring Pass

When the fan-out is time-driven, a recurring command replaces the self-re-enqueue driver. Each pass leases one batch of records and accepts one inbox command per record, so every record becomes its own leased message with its own retry and dead letter instead of sharing one retry fate for the whole page. Key each accept on the record identifier with `WithIdempotency`, so a repeated pass accepts no duplicate per-record command and two racing instances stay harmless. Report more work while batches stay full so the runner repeats the pass at once instead of waiting for the next interval. See [Recurring Commands](../policies/recurring-commands.md) for lease registration and pass reporting.

To store the pass in one store round trip, build the per-record items with the typed factories, convert each item with `InboxAcceptItem.From(item)`, and accept the batch with `AcceptBatchAsync`. Batch receipts return in input order.

## Next

- [Sagas](sagas.md) for per-correlation serialization and correlated progress state.
- [Durable Inbox](inbox.md) for lease, retry, and dead-letter behavior behind each page.
- [Recurring Commands](../policies/recurring-commands.md) for the poll loop that drives time-based fan-out passes.
