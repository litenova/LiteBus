# Amazon SQS Transport

The Amazon SQS transport publishes and consumes durable messages through SQS queues with long-poll receive and visibility handling. You register the AWS configuration once at the root, then attach SQS dispatch to a processor and SQS ingress to the inbox.

Prerequisites: [Broker Transports](README.md) for the shared dispatch options, ingress safety limits, routing order, and circuit breaker defaults.

## Why and When to Use

You use this transport when downstream services consume from SQS queues, when LocalStack stands in for AWS in development, or when you want queue-based buffering without running a broker. Ingress deletes a message only after the inbox accepts it, and a transient failure returns the message by extending its visibility with backoff.

You do not use standard queues when fulfillment steps must run in send order. Standard queues provide best-effort ordering, and strict sequencing requires a FIFO queue with a message group per order stream.

## Packages to Install

| Package | Role |
| --- | --- |
| `LiteBus.Transport.AwsSqs` | Publisher, consumer, and connection options |
| `LiteBus.Inbox.Dispatch.AwsSqs` | Inbox dispatch over SQS |
| `LiteBus.Outbox.Dispatch.AwsSqs` | Outbox dispatch over SQS |
| `LiteBus.Inbox.Ingress.AwsSqs` | Broker intake into `IInbox.AcceptAsync` |

Install inbox or outbox core and a storage package alongside the transport. The transport alone persists nothing.

## Register the Transport

```csharp
var ordersConnectionString = configuration.GetConnectionString("OrdersDb")!;
var queueUrl = "https://sqs.us-east-1.amazonaws.com/000000000000/orders-commands";

services.AddLiteBus(builder =>
{
    builder.AddAwsSqsTransport(new AwsSqsTransportOptions
    {
        Region = "us-east-1",
        ConnectivityCheckQueueUrl = queueUrl
    });
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
        commands.RegisterFromAssembly(typeof(Program).Assembly));

    builder.AddInbox(inbox =>
    {
        inbox.Contracts.Register<ShipOrderCommand>("orders.commands.ship", 1);
        inbox.UsePostgreSqlStorage(pg => pg.UseConnectionString(ordersConnectionString));
        inbox.UseAwsSqsDispatch(transport => transport.DefaultDestination = queueUrl);
        inbox.UseAwsSqsIngress(ingress =>
        {
            ingress.UseOptions(new AwsSqsInboxIngressOptions
            {
                Destination = queueUrl,
                ReceiveBatchSize = 10,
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
| `AddAwsSqsTransport` at the root | Composition rejects the SQS dispatch and ingress adapters |
| Storage adapter on the inbox or outbox | Composition fails when the processor has no store |
| `UseAwsSqsDispatch` on an axis that publishes outward | Leased rows never reach a queue |
| `UseAwsSqsIngress` with a queue URL destination | Queue messages are never accepted into the inbox |
| `EnableInboxProcessor` or `EnableOutboxProcessor` | Accepted or enqueued rows are never leased |
| `ConnectivityCheckQueueUrl` with read permission | The connectivity probe reports degraded |

Publish outbound events from the outbox with the matching dispatch registration:

```csharp
builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderSubmitted>("orders.order-submitted", 1);
    outbox.UsePostgreSqlStorage(pg => pg.UseConnectionString(ordersConnectionString));
    outbox.UseAwsSqsDispatch(transport => transport.DefaultDestination = queueUrl);
    outbox.EnableOutboxProcessor();
});
```

For LocalStack, set `ServiceUrl` to the local endpoint with test credentials instead of `Region`:

```csharp
new AwsSqsTransportOptions
{
    ServiceUrl = "http://localhost:4566",
    AccessKey = "test",
    SecretKey = "test",
    ConnectivityCheckQueueUrl = queueUrl
}
```

When `ServiceUrl` is set it takes precedence over `Region` and no region resolution is required. When both are `null`, the AWS SDK resolves the region from environment variables, the shared configuration file, or instance metadata, and a resolution failure surfaces as `AwsSqsTransportConfigurationException`. Dispatch settings follow the shared options in [Broker Transports](README.md); the SQS destination is a queue URL.

## Connection Options

| Property | Default | Notes |
| --- | --- | --- |
| `Region` | `null` | AWS region system name such as `us-east-1` |
| `ServiceUrl` | `null` | Custom endpoint for LocalStack or VPC endpoints |
| `AccessKey` and `SecretKey` | `null` | Explicit credentials; `null` uses the SDK chain |
| `ConnectivityCheckQueueUrl` | `null` | Queue whose ARN the readiness probe reads |
| `LongPollWaitTimeSeconds` | `20` | Receive wait time for long-poll calls |
| `VisibilityTimeoutSeconds` | `30` | Initial visibility timeout on receive |
| `RequeueVisibilityTimeoutSeconds` | `30` | Base visibility timeout applied on requeue |
| `MaxRequeueVisibilityTimeoutSeconds` | `900` | Cap on requeue visibility backoff |
| `RequeueBackoffMultiplier` | `2.0` | Multiplier per prior receive attempt |
| `PollBackoffInitial` and `PollBackoffMax` | 500 ms and 30 s | Delay after a full received batch fails |
| `PollBackoffMultiplier` | `2.0` | Multiplier per consecutive full-batch failure |

While a handler runs, the consumer extends visibility once every half of `VisibilityTimeoutSeconds`, so a long handler keeps its receipt handle alive.

## Inbox Ingress

`UseAwsSqsIngress` long-polls the `Destination` queue URL and accepts each message through `IInbox.AcceptAsync`. The message deletes only after acceptance succeeds. On transient accept failure with `RequeueOnFailure = true`, the consumer changes visibility with exponential backoff from `RequeueVisibilityTimeoutSeconds`, `RequeueBackoffMultiplier`, and `MaxRequeueVisibilityTimeoutSeconds`, using `ApproximateReceiveCount` when present. With `RequeueOnFailure = false`, the message deletes and the failure drains as poison. Poison failures are never requeued. When the consume loop faults, `StopAsync` completes without throwing and the terminal failure surfaces from `WaitUntilStoppedAsync`.

| Property | Default | Notes |
| --- | --- | --- |
| `Destination` | `""` (required) | Queue URL the ingress consumer polls |
| `ReceiveBatchSize` | `1` | Messages per receive call, from 1 through 10 |
| `RequeueOnFailure` | `true` | Changes visibility on failure instead of deleting |
| `Safety` | Shared defaults | Limits defined on [Broker Transports](README.md) |

`ReceiveBatchSize` maps to `MaxNumberOfMessages` on the receive request. Composition rejects values outside 1 through 10 instead of clamping them. SQS ingress enforces a handler concurrency of 1, so batch receive does not raise parallel handler execution on this transport.

## Standard and FIFO Queues

A destination whose queue URL ends in `.fifo` is treated as a FIFO queue. Dispatch then carries the deduplication key and message group from the publish request onto the send call, and SQS preserves order within each message group. Standard queues carry neither field, and SQS rejects FIFO parameters on a non-FIFO destination. Route each order stream to a stable message group when fulfillment steps for one order must stay sequenced.

## Wire Encoding

SQS message bodies are strings, so LiteBus sends a plain body after strict UTF-8 validation. A body with invalid UTF-8 or disallowed control bytes is base64-encoded and marked with a `litebus-content-encoding: base64` message attribute, and ingress decodes it back to the original bytes. SQS allows ten message attributes per message. LiteBus reserves mapper-owned attributes for route, content type, identifiers, correlation, and encoding, and serializes any remaining headers into a `litebus-headers` attribute when the full set would exceed ten. A received body that cannot be decoded, or a malformed packed header attribute, is deleted and the consumer continues with the next delivery.

## Guarantees

Delivery is at-least-once when the delete follows a successful accept, and handlers must tolerate redelivery. Requeue applies exponential visibility backoff. FIFO ordering holds only on FIFO queues within a message group, and cross-region failover is not part of this transport.

## Operations

The transport registers the `transport.sqs.connectivity` diagnostic check. Configure `ConnectivityCheckQueueUrl` and grant `sqs:GetQueueAttributes` on that queue; without a target the probe reports degraded because creating an SDK client does not verify broker access.

| Symptom | Action |
| --- | --- |
| Messages invisible too long after failure | Lower `RequeueVisibilityTimeoutSeconds` and check the queue dead-letter policy |
| Poll stalls after repeated failures | Inspect `PollBackoffMax` and fix store and accept errors |
| Connectivity probe degraded | Set `ConnectivityCheckQueueUrl` with narrow attribute-read permission |
| Out-of-order fulfillment steps | Move the stream to a FIFO queue with one message group per order |

## Next

- [Broker Transports](README.md) -- shared dispatch options, safety limits, routing, and circuit breaker defaults.
- [Azure Service Bus Transport](azure-service-bus.md) -- the same durable axes over Service Bus queues and subscriptions.
- [Diagnostics, Health Checks, and Telemetry](../../operations/diagnostics-and-health.md) -- read the connectivity probe and export transport metrics.
