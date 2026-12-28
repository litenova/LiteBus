# Apache Kafka Transport

The Apache Kafka transport publishes and consumes durable messages through Kafka topics with manual offset commits after acceptance. You register the bootstrap configuration once at the root, then attach Kafka dispatch to a processor and Kafka ingress to the inbox.

Prerequisites: [Broker Transports](README.md) for the shared dispatch options, ingress safety limits, routing order, and circuit breaker defaults.

## Why and When to Use

You use this transport when orders, payments, or fulfillment events already flow through Kafka topics and you want outbox rows to publish to those topics with the inbox store on the receiving side. Ingress commits an offset only after `IInbox.AcceptAsync` succeeds, so a failed accept leaves the record available for redelivery instead of losing it.

You do not use Kafka ingress when you need per-record parallel handlers inside one subscription. The Kafka ingress consumer runs one handler at a time, and ordering holds within a partition rather than across partitions.

## Packages to Install

| Package | Role |
| --- | --- |
| `LiteBus.Transport.Kafka` | Publisher, consumer, and connection options |
| `LiteBus.Inbox.Dispatch.Kafka` | Inbox dispatch over Kafka |
| `LiteBus.Outbox.Dispatch.Kafka` | Outbox dispatch over Kafka |
| `LiteBus.Inbox.Ingress.Kafka` | Broker intake into `IInbox.AcceptAsync` |

Install inbox or outbox core and a storage package alongside the transport. The transport alone persists nothing.

## Register the Transport

```csharp
var ordersConnectionString = configuration.GetConnectionString("OrdersDb")!;

services.AddLiteBus(builder =>
{
    builder.AddKafkaTransport(new KafkaTransportOptions
    {
        BootstrapServers = "localhost:9092",
        ConnectivityCheckTimeout = TimeSpan.FromSeconds(3)
    });
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
        commands.RegisterFromAssembly(typeof(Program).Assembly));

    builder.AddInbox(inbox =>
    {
        inbox.Contracts.Register<ShipOrderCommand>("orders.commands.ship", 1);
        inbox.UsePostgreSqlStorage(pg => pg.UseConnectionString(ordersConnectionString));
        inbox.UseKafkaDispatch(transport => transport.DefaultDestination = "orders.commands");
        inbox.UseKafkaIngress(ingress =>
        {
            ingress.UseOptions(new KafkaInboxIngressOptions
            {
                Destination = "orders.commands",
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
| `AddKafkaTransport` at the root | Composition rejects the Kafka dispatch and ingress adapters |
| `BootstrapServers` in `KafkaTransportOptions` | Composition fails because the option is required |
| Storage adapter on the inbox or outbox | Composition fails when the processor has no store |
| `UseKafkaDispatch` on an axis that publishes outward | Leased rows never reach a topic |
| `UseKafkaIngress` with a topic destination | Topic records are never accepted into the inbox |
| `EnableInboxProcessor` or `EnableOutboxProcessor` | Accepted or enqueued rows are never leased |

Publish outbound events from the outbox with the matching dispatch registration:

```csharp
builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderSubmitted>("orders.order-submitted", 1);
    outbox.UsePostgreSqlStorage(pg => pg.UseConnectionString(ordersConnectionString));
    outbox.UseKafkaDispatch(transport => transport.DefaultDestination = "orders.events");
    outbox.EnableOutboxProcessor();
});
```

The destination names the Kafka topic, and the resolved route follows the shared routing order in [Broker Transports](README.md). Shared dispatch settings, including `DefaultDestination` and `ResolveRoute`, are defined there and are not repeated on this page.

## Connection Options

| Property | Default | Notes |
| --- | --- | --- |
| `BootstrapServers` | required | Broker list passed to the Kafka client |
| `ClientId` | `null` | Client identifier for producer and consumer clients |
| `ConsumerGroupId` | `litebus-transport` | Consumer group used by ingress |
| `MessageTimeoutMs` | `null` | Producer message timeout; `null` keeps the SDK default |
| `MessageSendMaxRetries` | `null` | Producer send retries; `null` keeps the SDK default |
| `SocketTimeoutMs` | `null` | Producer socket timeout; `null` keeps the SDK default |
| `ConnectivityCheckTimeout` | 5 s | Timeout for the readiness cluster-description request |
| `SeekFailureBackoffInitial` | 250 ms | Delay before re-reading after a failed seek |
| `SeekFailureBackoffMax` | 30 s | Cap on seek backoff |
| `SeekFailureBackoffMultiplier` | `2.0` | Per-offset failure multiplier |

The producer timeout and retry settings affect dispatch only. They do not change the ingress consume loop. LiteBus exposes no Kafka prefetch setting, because the consume loop returns records one at a time from the client fetch queue.

## Inbox Ingress

`UseKafkaIngress` consumes the `Destination` topic in `ConsumerGroupId` and accepts each record through `IInbox.AcceptAsync`. The offset commits only after acceptance succeeds. On transient accept failure with `RequeueOnFailure = true`, the consumer seeks back to the failed offset before the next consume and retries with the seek backoff schedule from `KafkaTransportOptions`. A seek that fails transiently, for example during a rebalance, retries until it succeeds or shutdown cancels it. Poison failures are never requeued.

Each consumer instance owns a dedicated Kafka client. Starting a second subscription does not replace the first, and consumers that share `ConsumerGroupId` coordinate as one group. `StopAsync` closes the owned client so group membership releases promptly. When the consume loop faults, `StopAsync` completes without throwing and the terminal failure surfaces from `WaitUntilStoppedAsync`. After a transient poll error the consumer backs off for one second and resumes polling; only a fatal client error faults the loop.

| Property | Default | Notes |
| --- | --- | --- |
| `Destination` | `""` (required) | Topic the ingress consumer subscribes to |
| `RequeueOnFailure` | `true` | Seeks back to the failed offset on transient failure |
| `Safety` | Shared defaults | Limits defined on [Broker Transports](README.md) |

Kafka ingress enforces a handler concurrency of 1, so the configured `MaxInFlightMessages` value does not raise parallelism on this transport. Body size, identity, header trust, batching, and authorization settings come from the shared safety options.

## Guarantees

Delivery is at-least-once when the handler settles after a successful accept or dispatch, and handlers must tolerate redelivery. Ordering holds within a partition and not across partitions. Exactly-once side effects are not guaranteed.

## Operations

The transport registers the `transport.kafka.connectivity` diagnostic check, which uses an asynchronous cluster-description request bounded by `ConnectivityCheckTimeout`.

| Symptom | Action |
| --- | --- |
| Same record reprocessed repeatedly | Fix the accept or dispatch failure and verify idempotency |
| Consumer stuck on one offset | Inspect store availability and repeated seek logs |
| No ingress deliveries | Confirm topic name, consumer group, and broker ACLs |
| Connectivity check unhealthy | Fix bootstrap reachability, TLS or SASL settings, and ACLs |

Monitor consumer lag, seek retry rate, and inbox and outbox row counts.

## Next

- [Broker Transports](README.md) -- shared dispatch options, safety limits, routing, and circuit breaker defaults.
- [Amazon SQS Transport](aws-sqs.md) -- the same durable axes over SQS queues with long-poll receive.
- [Diagnostics, Health Checks, and Telemetry](../../operations/diagnostics-and-health.md) -- read the connectivity probe and export transport metrics.
