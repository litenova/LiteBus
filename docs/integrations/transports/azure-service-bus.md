# Azure Service Bus Transport

The Azure Service Bus transport publishes durable messages to Service Bus queues and accepts them back with peek-lock settlement. You register the namespace connection once at the root, then attach Service Bus dispatch to a processor and ingress to the inbox.

Prerequisites: [Broker Transports](README.md) for the shared dispatch options, ingress safety limits, routing order, and circuit breaker defaults.

## Why and When to Use

You use this transport when services already exchange orders and payment commands through Service Bus queues or topic subscriptions, and you want leased rows to publish and accept under peek-lock settlement. Ingress completes a message only after the inbox accepts it, so an accept failure abandons the lock and the broker redelivers the message.

You do not use plain queues when each fulfillment stream needs ordered processing. Service Bus gives no FIFO ordering on queues or subscriptions without sessions, and this ingress adapter configures queues and topic subscriptions rather than session entities.

## Packages to Install

| Package | Role |
| --- | --- |
| `LiteBus.Transport.AzureServiceBus` | Publisher, consumer, and connection options |
| `LiteBus.Inbox.Dispatch.AzureServiceBus` | Inbox dispatch over Service Bus |
| `LiteBus.Outbox.Dispatch.AzureServiceBus` | Outbox dispatch over Service Bus |
| `LiteBus.Inbox.Ingress.AzureServiceBus` | Broker intake into `IInbox.AcceptAsync` |

Install inbox or outbox core and a storage package alongside the transport. The transport alone persists nothing.

## Register the Transport

```csharp
var ordersConnectionString = configuration.GetConnectionString("OrdersDb")!;

services.AddLiteBus(builder =>
{
    builder.AddAzureServiceBusTransport(new AzureServiceBusTransportOptions
    {
        ConnectionString = configuration.GetConnectionString("ServiceBus")!,
        ConnectivityCheckTarget = new AzureServiceBusQueueDiagnosticTarget("orders-ingress")
    });
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
        commands.RegisterFromAssembly(typeof(Program).Assembly));

    builder.AddInbox(inbox =>
    {
        inbox.Contracts.Register<ShipOrderCommand>("orders.commands.ship", 1);
        inbox.UsePostgreSqlStorage(pg => pg.UseConnectionString(ordersConnectionString));
        inbox.UseAzureServiceBusDispatch(transport => transport.DefaultDestination = "orders-ingress");
        inbox.UseAzureServiceBusIngress(ingress =>
        {
            ingress.UseOptions(new AzureServiceBusInboxIngressOptions
            {
                Destination = "orders-ingress",
                PrefetchCount = 10,
                MaxConcurrentCalls = 4,
                RequeueOnFailure = true
            });
        });
        inbox.EnableInboxProcessor();
    });
});
```

Register exactly one dispatcher per inbox and per outbox. A second dispatcher registration on the same axis fails composition.

| Required or optional | Failure mode if omitted |
| --- | --- |
| `AddAzureServiceBusTransport` at the root | Composition rejects the Service Bus adapters |
| Storage adapter on the inbox or outbox | Composition fails when the processor has no store |
| `UseAzureServiceBusDispatch` on an axis that publishes outward | Leased rows never reach the namespace |
| `UseAzureServiceBusIngress` with a destination | Broker messages are never accepted into the inbox |
| `EnableInboxProcessor` or `EnableOutboxProcessor` | Accepted or enqueued rows are never leased |
| `ConnectivityCheckTarget` | The connectivity probe reports degraded |

Publish outbound events from the outbox with the matching dispatch registration:

```csharp
builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderSubmitted>("orders.order-submitted", 1);
    outbox.UsePostgreSqlStorage(pg => pg.UseConnectionString(ordersConnectionString));
    outbox.UseAzureServiceBusDispatch(transport => transport.DefaultDestination = "orders-events");
    outbox.EnableOutboxProcessor();
});
```

The destination names a queue, or a topic when ingress sets `SubscriptionName`. Dispatch settings follow the shared options in [Broker Transports](README.md).

## Connection Options

| Property | Default | Notes |
| --- | --- | --- |
| `ConnectionString` | required | Namespace or emulator connection string |
| `ClientId` | `null` | Client identifier passed to the Service Bus client |
| `ConnectivityCheckTarget` | `null` | Queue or subscription peeked by the readiness probe |
| `ConsumerErrorRetryInterval` | 5 s | Initial delay before a processor restart |
| `ConsumerErrorRetryMaxInterval` | 60 s | Cap on processor restart backoff |

The transport registers the `transport.azure_service_bus.connectivity` diagnostic check. The probe peeks at the configured target without locking or settling a message, and constructing the client alone does not open a broker connection, so an unset target reports degraded. Grant listen permission on the target entity and configure one of the two target types:

```csharp
AzureServiceBusDiagnosticTarget queueTarget =
    new AzureServiceBusQueueDiagnosticTarget("orders-ingress");
AzureServiceBusDiagnosticTarget subscriptionTarget =
    new AzureServiceBusSubscriptionDiagnosticTarget("orders-events", "fulfillment");
```

The queue target takes a queue name. The subscription target takes a topic name and a subscription name.

## Inbox Ingress

`UseAzureServiceBusIngress` consumes `Destination` as a queue, or as a topic subscription when `SubscriptionName` is set, and accepts each message through `IInbox.AcceptAsync`. The message completes only after acceptance succeeds. On transient accept failure with `RequeueOnFailure = true`, the consumer abandons the lock so the broker redelivers the message. With `RequeueOnFailure = false`, the message is dead-lettered through the failure settlement and the failure drains as poison. Poison failures are never requeued. A message with `DeliveryCount` above 1 surfaces as `TransportMessage.Redelivered`.

| Property | Default | Notes |
| --- | --- | --- |
| `Destination` | `""` (required) | Queue name, or topic name with a subscription |
| `SubscriptionName` | `null` | Subscription consumed when the destination is a topic |
| `RequeueOnFailure` | `true` | Abandons the lock on failure instead of completing |
| `PrefetchCount` | `0` | Messages eagerly cached by the Service Bus client |
| `MaxConcurrentCalls` | `null` | Processor callback limit; `null` keeps the SDK default of 1 |
| `Safety` | Shared defaults | Limits defined on [Broker Transports](README.md) |

Azure Service Bus defines `PrefetchCount` and `MaxConcurrentCalls` as separate processor settings. Keep the prefetch cache large enough to feed the requested callback concurrency. The enforced handler concurrency is the lower of `Safety.MaxInFlightMessages` and `MaxConcurrentCalls`, so both values must rise together when LiteBus handlers need parallelism.

## Queues, Topics, and Sessions

A queue destination routes payment and shipping commands to one consuming service. A topic destination with `SubscriptionName` fans published events out to one subscription per consuming service, each with its own delivery state. This ingress adapter creates a standard Service Bus processor for either shape. It exposes no session-id option, so do not rely on Service Bus sessions for per-order ordering through LiteBus ingress. Sequence fulfillment steps that must stay ordered by keeping one stream in one queue and a handler concurrency of 1, or by ordering inside the handler from stored state.

## Guarantees

Delivery is at-least-once when completion follows a successful accept, and handlers must tolerate redelivery. Abandon on requeue and `DeliveryCount` above 1 as the redelivered flag are guaranteed. FIFO ordering and cross-region failover are not guaranteed by this transport.

## Operations

| Symptom | Action |
| --- | --- |
| Messages stuck under peek-lock | Inspect accept failures and store health |
| Same message redelivers repeatedly | Confirm idempotency keys on ingress metadata and fix the accept failure |
| Connectivity probe degraded | Configure a queue or subscription `ConnectivityCheckTarget` |
| Handler parallelism stays at 1 | Raise both `Safety.MaxInFlightMessages` and `MaxConcurrentCalls` |

## Next

- [Broker Transports](README.md) -- shared dispatch options, safety limits, routing, and circuit breaker defaults.
- [In-Memory Transport](in-memory.md) -- run the same dispatch and ingress paths without a namespace in tests.
- [Diagnostics, Health Checks, and Telemetry](../../operations/diagnostics-and-health.md) -- read the connectivity probe and export transport metrics.
