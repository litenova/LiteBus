# In-Memory Transport

The in-memory transport publishes and consumes durable messages inside one process without an external broker or durable storage. You register it at the root for local development and tests, then attach the same dispatch and ingress adapters you use with a real broker.

Prerequisites: [Broker Transports](README.md) for the shared dispatch options, ingress safety limits, routing order, and circuit breaker defaults.

## Why and When to Use

You use this transport when you develop or test order and payment flows on one machine and want the inbox processor, outbox processor, dispatch, and ingress paths to run without installing RabbitMQ, Kafka, SQS, or a Service Bus namespace. The publisher and consumer implement the same transport contracts as the external brokers, so registration code changes only in the transport and dispatch calls.

You do not use this transport across processes or hosts. Queued messages live in process memory and do not survive a restart, and nothing delivers to a second instance of your service.

## Packages to Install

| Package | Role |
| --- | --- |
| `LiteBus.Transport.InMemory` | Publisher, consumer, and broker options |
| `LiteBus.Inbox.Dispatch.InMemory` | Inbox dispatch in process |
| `LiteBus.Outbox.Dispatch.InMemory` | Outbox dispatch in process |
| `LiteBus.Inbox.Ingress.InMemory` | In-process intake into `IInbox.AcceptAsync` |

Add inbox or outbox core and a storage package alongside the transport. In-memory storage keeps a development host self-contained, and the transport alone persists nothing.

## Register the Transport

```csharp
services.AddLiteBus(builder =>
{
    builder.AddInMemoryTransport();
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
        commands.RegisterFromAssembly(typeof(Program).Assembly));

    builder.AddInbox(inbox =>
    {
        inbox.Contracts.Register<ShipOrderCommand>("orders.commands.ship", 1);
        inbox.UseInMemoryStorage();
        inbox.UseInMemoryDispatch(transport => transport.DefaultDestination = "orders.commands");
        inbox.UseInMemoryIngress(ingress =>
        {
            ingress.UseOptions(new InMemoryInboxIngressOptions
            {
                Destination = "orders.commands",
                RequeueOnFailure = true
            });
        });
        inbox.EnableInboxProcessor();
    });
});
```

`AddInMemoryTransport` registers the shared broker at the root, and dispatch and ingress require that module. Register exactly one dispatcher per inbox and per outbox. A second dispatcher registration on the same axis fails composition.

| Required or optional | Failure mode if omitted |
| --- | --- |
| `AddInMemoryTransport` at the root | Composition rejects the in-memory dispatch and ingress adapters |
| Storage adapter on the inbox or outbox | Composition fails when the processor has no store |
| `UseInMemoryDispatch` on an axis that publishes outward | Leased rows never reach a destination |
| `UseInMemoryIngress` with a destination | Messages are never accepted into the inbox |
| `EnableInboxProcessor` or `EnableOutboxProcessor` | Accepted or enqueued rows are never leased |

Publish outbound events from the outbox with the matching dispatch registration:

```csharp
builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderSubmitted>("orders.order-submitted", 1);
    outbox.UseInMemoryStorage();
    outbox.UseInMemoryDispatch(transport => transport.DefaultDestination = "orders.events");
    outbox.EnableOutboxProcessor();
});
```

Dispatch settings follow the shared options in [Broker Transports](README.md). The destination names a logical process-local destination, and the resolved route follows the shared routing order.

## Connection Options

| Property | Default | Notes |
| --- | --- | --- |
| `DestinationCapacity` | `1024` | Queued and in-flight deliveries admitted per destination |

Set capacity with `AddInMemoryTransport(new InMemoryTransportOptions { DestinationCapacity = 256 })` when a test needs a smaller bound. Values below 1 are rejected at composition. When a destination reaches capacity, `PublishAsync` waits asynchronously until a delivery settles or the caller cancels. The transport drops no writes. `AcceptAsync` and `DiscardAsync` release the capacity reservation, and `ReturnToQueueAsync` re-enqueues with `Redelivered = true` while retaining the reservation, so a waiting publisher cannot take the only slot and block redelivery.

## Inbox Ingress

`UseInMemoryIngress` subscribes to the configured destination and accepts each delivery through `IInbox.AcceptAsync`. On transient accept failure with `RequeueOnFailure = true`, the delivery re-enqueues with `Redelivered = true`. With `RequeueOnFailure = false`, the delivery is discarded. Poison failures are never requeued. A handler that returns without settling counts as unprocessed, and the delivery returns to the destination with `Redelivered = true` instead of dropping, so handlers settle with `AcceptAsync`, `DiscardAsync`, or `ReturnToQueueAsync` before returning.

| Property | Default | Notes |
| --- | --- | --- |
| `Destination` | `""` (required) | Logical destination the ingress consumer subscribes to |
| `RequeueOnFailure` | `true` | Re-enqueues transient failures with `Redelivered = true` |
| `Safety` | Shared defaults | Limits defined on [Broker Transports](README.md) |

In-memory ingress enforces a handler concurrency of 1. Batch acceptance still applies: with `Safety.EnableBatchAccept` set, the consumer buffers deliveries and accepts them in batches under the shared `BatchSize` and `BatchMaxWait` limits.

## Guarantees

Delivery is at-least-once within the process, and full destinations wait for capacity instead of dropping messages. Durability across restarts, delivery across processes, and production broker behavior under load are not guaranteed.

## Operations

Circuit breaker state is exported on the shared transport meter with `litebus.transport.broker` set to `inmemory`.

| Symptom | Action |
| --- | --- |
| Publisher stalls | Start the ingress consumer and drain the destination before raising capacity |
| Same message reprocessed repeatedly | Fix the root accept failure; redelivery retains its capacity slot by design |
| Messages vanish on restart | Expected for this transport; move the host to a durable broker and store |

## Next

- [Broker Transports](README.md) -- shared dispatch options, safety limits, routing, and circuit breaker defaults.
- [RabbitMQ and AMQP Transport](rabbitmq-amqp.md) -- move a local host to a durable AMQP broker with the same registration shape.
- [Testing](../../testing/README.md) -- run dispatch and ingress tests without external infrastructure.
