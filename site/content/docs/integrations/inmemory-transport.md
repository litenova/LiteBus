# In-Memory Transport

`LiteBus.Transport.InMemory` is a process-local channel broker for tests and local workflows. It implements the same `ITransportPublisher` and `IMessageConsumer` contracts as the external brokers, so dispatch and ingress code paths run unchanged without a broker. It is not durable. Queued messages live in process memory and do not survive a restart.

**Production tier: GA** for tests and local workflows. It is not a production broker replacement: it offers no durability and no cross-process delivery.

## Packages to Install

| Package | Role |
| --- | --- |
| `LiteBus.Transport.InMemory` | `ITransportPublisher`, `InMemoryConsumer`, `InMemoryTransportBroker` |
| `LiteBus.Inbox.Dispatch.InMemory` | Outbound command dispatch from inbox processor |
| `LiteBus.Outbox.Dispatch.InMemory` | Outbound event publish from outbox processor |
| `LiteBus.Inbox.Ingress.InMemory` | In-process intake into `IInbox.AcceptAsync` |

Add inbox or outbox core and a storage package alongside the transport. The transport alone persists nothing.

## Registration

```csharp
services.AddLiteBus(builder =>
{
    builder.AddInMemoryTransport(new InMemoryTransportOptions
    {
        DestinationCapacity = 256
    });
    builder.AddMessaging(_ => { });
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

`AddInMemoryTransport` registers the shared broker at the root. Dispatch and ingress require that module. Register exactly one dispatcher per inbox or outbox, because a second dispatcher registration throws `LiteBusConfigurationException`. Omit the options argument to use the default capacity of 1024 unsettled deliveries per destination.

## Dispatch Options

Dispatch applies to both the inbox and outbox adapters for this transport and is configured in the `UseInMemoryDispatch` lambda through `TransportInboxDispatcherOptions` (inbox) or `TransportOutboxDispatcherOptions` (outbox): `DefaultDestination` (unset by default), `ContentType` (default `application/json`), `Persistent` (default `true`), `Mandatory` (default `true`), `ResolveRoute` (default `null`), and `ValidatePayloadBeforeDispatch` (default `false`); the outbox options also carry `TenantRoutingStrategy`. The full dispatch options table, including the AMQP behavior of `Mandatory` and `Persistent`, is on the [AMQP Transport](amqp.md) page.

## Options Reference

| Type | Property | Default | Notes |
| --- | --- | --- | --- |
| `InMemoryTransportOptions` | `DestinationCapacity` | `1024` | Maximum queued and in-flight deliveries admitted per destination. Must be positive and is validated during composition. |
| `InMemoryInboxIngressOptions` | `Destination` | `""` (required) | Logical queue name the ingress consumer subscribes to |
| | `RequeueOnFailure` | `true` | Re-enqueue with `Redelivered = true` on transient accept failure |
| | `Safety.MaxInFlightMessages` | `32` | Maximum concurrent deliveries admitted by the ingress consumer |
| | `Safety.EnableBatchAccept` | `false` | Buffer deliveries and accept them in batches instead of one at a time |
| | `Safety.BatchSize` | 10 | Buffered deliveries that trigger a batch flush. Must be at least 1 |
| | `Safety.BatchMaxWait` | 200 ms | Longest wait before a partial batch flushes. Must be positive when `EnableBatchAccept` is `true` |

When a destination reaches capacity, `PublishAsync` waits asynchronously until a delivery settles or the caller cancels. The transport does not drop old or new writes. `AcceptAsync` and `DiscardAsync` release the delivery's capacity reservation. `ReturnToQueueAsync` re-enqueues with `Redelivered = true` and retains the reservation, so a waiting publisher cannot take the only slot and deadlock redelivery.

When `Safety.EnableBatchAccept` is `true`, the ingress consumer buffers up to `Safety.BatchSize` deliveries (default 10) and accepts them in one batch, flushing a partial batch after `Safety.BatchMaxWait` (default 200 milliseconds). `BatchMaxWait` must be positive when batching is enabled, because a zero wait never flushes partial batches.

A handler that returns successfully without settling is treated as unprocessed. The delivery is returned to the destination with `Redelivered = true` instead of being dropped, so always settle with `AcceptAsync`, `DiscardAsync`, or `ReturnToQueueAsync` before returning.

## Guarantees and Non-Guarantees

| Guaranteed | Not guaranteed |
| --- | --- |
| At-least-once delivery within the process | Durability across restarts |
| Same `TransportMessage` contract as external brokers | Delivery across processes or hosts |
| Full destinations wait for capacity; nothing is dropped | Production broker behavior under load |

## Operations

| Symptom | Check | Action |
| --- | --- | --- |
| Publisher stalls | Destination depth, consumer running | Start the ingress consumer and drain the destination before raising capacity |
| Same message reprocessed repeatedly | Accept failure logs | Fix the root accept failure. Redelivery retains its capacity slot by design. |

Shared circuit-breaker gauges are tagged `litebus.transport.broker="inmemory"` on the `LiteBus.Transport` meter.

## Tests

| Scenario | Location |
| --- | --- |
| Publish and consume delivery | `LiteBus.Transport.UnitTests` (`InMemory/`) |
| Requeue redelivery and handler-throw requeue | `LiteBus.Transport.UnitTests` (`InMemory/`) |
| Full destination waits; canceled wait releases | `LiteBus.Transport.UnitTests` (`InMemory/`) |
| Ingress end-to-end | `LiteBus.Durable.IntegrationTests` (`Ingress/InMemory/`) |
| Inbox and outbox dispatch round-trip | `LiteBus.Durable.IntegrationTests` (`Dispatch/Inbox/InMemory/`, `Dispatch/Outbox/InMemory/`) |

## Related Docs

* [AMQP Transport](amqp.md)
* [Reliable Messaging](../reliable-messaging/README.md)
* [Integration Tests](../testing/integration-tests.md)
