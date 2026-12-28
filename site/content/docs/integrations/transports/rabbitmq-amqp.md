# RabbitMQ and AMQP Transport

The RabbitMQ and AMQP transport publishes and consumes durable messages through an AMQP 0.9.1 broker such as RabbitMQ or LavinMQ. You register the connection once at the root, then attach AMQP dispatch to the inbox or outbox processor and AMQP ingress to the inbox.

Prerequisites: [Broker Transports](README.md) for the shared dispatch options, ingress safety limits, routing order, and circuit breaker defaults.

## Why and When to Use

You use this transport when your services already exchange commands and events through RabbitMQ queues and exchanges, and you want leased inbox and outbox rows to publish and accept through the same broker. The outbox processor keeps owning leasing and retries, so a broker outage delays publication instead of losing the stored event.

You do not use this transport inside one process for local handling. In-process dispatch runs handlers without a broker connection, and the in-memory transport covers tests that still need the dispatch and ingress code paths.

## Packages to Install

| Package | Role |
| --- | --- |
| `LiteBus.Transport.Amqp` | Publisher, consumer, and connection options |
| `LiteBus.Inbox.Dispatch.Amqp` | Inbox dispatch over AMQP |
| `LiteBus.Outbox.Dispatch.Amqp` | Outbox dispatch over AMQP |
| `LiteBus.Inbox.Ingress.Amqp` | Broker intake into `IInbox.AcceptAsync` |
| `LiteBus.Transport.Amqp.Extensions.OpenTelemetry` | Optional circuit breaker metrics registration |

Install inbox or outbox core and a storage package alongside the transport. The transport alone persists nothing.

## Register the Transport

```csharp
var dataSource = NpgsqlDataSource.Create(configuration.GetConnectionString("OrdersDb")!);

services.AddLiteBus(builder =>
{
    builder.AddAmqpTransport(new AmqpConnectionOptions
    {
        Uri = new Uri(configuration.GetConnectionString("Amqp")!)
    });
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
        commands.RegisterFromAssembly(typeof(Program).Assembly));

    builder.AddInbox(inbox =>
    {
        inbox.Contracts.Register<ProcessPaymentCommand>("payments.process-payment", 1);
        inbox.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
        inbox.UseAmqpDispatch(transport => transport.DefaultDestination = "orders.commands");
        inbox.UseAmqpIngress(ingress =>
        {
            ingress.UseOptions(new AmqpInboxIngressOptions
            {
                QueueName = "orders.commands",
                PrefetchCount = 10,
                RequeueOnFailure = true
            });
        });
        inbox.EnableInboxProcessor();
    });
});
```

`AddAmqpTransport` owns the broker connection at the root. Dispatch and ingress require that module and share its publisher and consumer, so broker connection settings belong on `AmqpConnectionOptions` and never on dispatch or ingress options.

| Required or optional | Failure mode if omitted |
| --- | --- |
| `AddAmqpTransport` at the root | Composition rejects the AMQP dispatch and ingress adapters |
| Storage adapter on the inbox or outbox | Composition fails when the processor has no store |
| `UseAmqpDispatch` on an axis that publishes outward | Leased rows never reach the broker |
| `UseAmqpIngress` with a queue name | Broker commands are never accepted into the inbox |
| `EnableInboxProcessor` or `EnableOutboxProcessor` | Accepted or enqueued rows are never leased |

## Connection Options

| Property | Default | Notes |
| --- | --- | --- |
| `Uri` | `null` | Overrides host, port, credentials, and virtual host |
| `HostName` | `localhost` | Broker host name when `Uri` is unset |
| `Port` | `5672` | Broker port, from 1 through 65535 |
| `VirtualHost` | `/` | AMQP virtual host |
| `UserName` and `Password` | `guest` | Broker credentials |
| `ClientProvidedName` | `null` | Connection name shown in broker tools |
| `AutomaticRecoveryEnabled` | `true` | Recreates dropped connections and channels |
| `NetworkRecoveryInterval` | 5 s | Delay between recovery attempts |
| `CircuitBreaker.FailureThreshold` | `5` | Consecutive failures before the circuit opens; 0 disables it |
| `CircuitBreaker.BreakDuration` | 30 s | Rejection window after the circuit opens |

When `Uri` is set it must be absolute with the `amqp` or `amqps` scheme and a host, and it overrides `HostName`, `Port`, `UserName`, `Password`, and `VirtualHost`. After a connection drop, automatic recovery recreates the connection and its channels and the broker redelivers in-flight deliveries, so handlers must stay idempotent.

To publish through the default exchange, set `DefaultDestination` to `string.Empty` and let the route be the target queue name. LiteBus uses that queue route as the publisher circuit scope. A named exchange scopes the circuit to that exchange, so failures on one exchange do not open another exchange's circuit.

Neutral consumers started through `IMessageConsumer` with default `TransportConsumerOptions` use unlimited AMQP prefetch, because a `PrefetchCount` of 0 maps to the broker's unlimited native window. `MaxInFlightMessages` bounds concurrent handlers but does not stop the broker from pushing prefetched deliveries into client memory. Set an explicit `PrefetchCount` when you consume from a large backlog with slow handlers. The `StartAsync` cancellation token cancels subscription startup only; call `StopAsync` to end a running subscription.

## Outbox Dispatch

Register outbox dispatch on the outbox builder with `UseAmqpDispatch`, then enable the outbox processor:

```csharp
services.AddLiteBus(builder =>
{
    builder.AddAmqpTransport(new AmqpConnectionOptions
    {
        Uri = new Uri(configuration.GetConnectionString("Amqp")!)
    });
    builder.AddMessaging(_ => { });
    builder.AddOutbox(outbox =>
    {
        outbox.Contracts.Register<OrderSubmitted>("orders.order-submitted", 1);
        outbox.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
        outbox.UseAmqpDispatch(transport => transport.DefaultDestination = "orders.events");
        outbox.EnableOutboxProcessor();
    });
});
```

The publisher sends the destination as the exchange and the resolved route as the routing key. The message body is the persisted JSON payload, and `TransportEnvelopeHeaderMapper` copies envelope metadata into AMQP properties and headers. Shared settings such as `DefaultDestination`, `ContentType`, `Persistent`, `Mandatory`, and `ResolveRoute` are defined once on [Broker Transports](README.md).

AMQP honors two of those settings directly. `Persistent` requests persistent delivery mode on the message properties. `Mandatory` defaults to `true`, so a publish the broker returns as unroutable fails with `AmqpMessageReturnedException` and the leased envelope retries instead of disappearing. Set `Mandatory` to `false` only when you accept silent broker drops of unroutable messages.

## Inbox Dispatch

Register inbox dispatch with `UseAmqpDispatch` on the inbox builder, as in the first registration sample on this page. The inbox processor leases accepted rows and the AMQP dispatcher publishes each leased command to the configured exchange. Use this direction when the inbox acts as an outbound command bus to a remote service that runs its own AMQP ingress. When the remote service instead executes locally, register `UseInProcessDispatch()` and no broker dispatch on that axis.

## Inbox Ingress

`UseAmqpIngress` consumes the configured queue and accepts each delivery through `IInbox.AcceptAsync`. The consumer acknowledges with `basic.ack` only after the store accepts the row. On transient accept failure with `RequeueOnFailure = true`, the consumer negative-acknowledges with requeue so the broker redelivers the message. With `RequeueOnFailure = false`, the delivery drains instead of requeueing. Poison failures are never requeued in either setting.

| Property | Default | Notes |
| --- | --- | --- |
| `QueueName` | `""` (required) | Queue the ingress consumer subscribes to |
| `PrefetchCount` | `10` | Broker-side prefetch window for unacknowledged deliveries |
| `DeclareQueue` | `true` | Declares the queue before consuming |
| `DurableQueue` | `true` | Declares the queue as durable |
| `RequeueOnFailure` | `true` | Requeues transient accept failures |

Ingress identity is queue-scoped. Publishers must send `litebus-contract-name` and `litebus-contract-version`. With `Safety.TrustApplicationHeaders` at its default `false`, the AMQP `message-id` drives broker-scoped deduplication, so a redelivery after a successful accept does not create a duplicate inbox row. When the store accepts a row but the acknowledgement fails, the consumer requeues the delivery and RabbitMQ redelivery is absorbed by the existing inbox row. Set `TrustApplicationHeaders` to `true` only on an authenticated binding, and the `litebus-message-id` header then supplies identity instead. Correlation headers are always honored, and `Safety.AuthorizeDeliveryAsync` can enforce tenant or contract policy before acceptance. Body size, batching, and concurrency limits live on the shared safety options in [Broker Transports](README.md).

## Guarantees

Delivery is at-least-once when the acknowledgement follows a successful accept, and handlers must tolerate redelivery. Each delivery settles at most once: a repeat acknowledgement for the same delivery is ignored. Ordering across competing consumers is not guaranteed, and neither is exactly-once side effects.

## Operations

The transport registers the `transport.amqp.connectivity` diagnostic check. Circuit state appears on the `LiteBus.Transport` meter under the `litebus.transport.circuit_breaker.open` gauge with `litebus.transport.broker` set to `amqp`.

| Symptom | Action |
| --- | --- |
| Messages requeue indefinitely | Fix the accept failure and verify idempotency keys |
| No ingress deliveries | Confirm queue name, virtual host, and credentials |
| Circuit breaker open | Inspect broker connectivity and recovery settings |
| Client memory grows on a backlog | Set an explicit ingress `PrefetchCount` |

## OpenTelemetry

Install `LiteBus.Transport.Amqp.Extensions.OpenTelemetry` and add its metrics registration to your meter provider:

```csharp
services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics.AddLiteBusAmqpMetrics());
```

`AddLiteBusAmqpMetrics()` subscribes the shared `LiteBus.Transport` meter, so AMQP circuit breaker instruments appear with `litebus.transport.broker` set to `amqp`. Publish and consume activities use the shared transport activity source and carry the messaging system, destination, and routing key attributes.

## Next

- [Broker Transports](README.md) -- shared dispatch options, safety limits, routing, and circuit breaker defaults.
- [Apache Kafka Transport](kafka.md) -- the same durable axes over Kafka topics and consumer groups.
- [Diagnostics, Health Checks, and Telemetry](../../operations/diagnostics-and-health.md) -- export transport metrics and read the connectivity probe.
