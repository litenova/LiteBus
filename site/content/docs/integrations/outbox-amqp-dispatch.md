# Outbox AMQP Dispatch

`outbox.UseAmqpDispatch(...)`, from `LiteBus.Outbox.Dispatch.Amqp`, publishes leased outbox envelopes to an AMQP 0.9.1 broker. Register the shared transport once at the root.

## When to Use It

Use transport dispatch when integration events leave the process and reach downstream consumers through RabbitMQ or LavinMQ. The outbox processor still owns leasing, retries, and dead-letter state.

For in-process replay into LiteBus event handlers, use `UseInProcessDispatch()` from `LiteBus.Outbox.Dispatch.InProcess`.

## Registration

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
        outbox.UseInMemoryStorage(); // or UsePostgreSqlStorage / UseEntityFrameworkCoreStorage
        outbox.UseAmqpDispatch(o => o.DefaultDestination = "orders.order-submitted");
        outbox.EnableOutboxProcessor();
    });
});
```

`UseAmqpDispatch` requires the root AMQP transport module and only configures durable envelope routing. Register exactly one dispatcher per outbox, because a second dispatcher registration throws `LiteBusConfigurationException`.

## Routing

| Outbox field | AMQP target |
|---|---|
| `Topic` | Route when set; the destination exchange comes from `DefaultDestination` |
| `ContractName` | Fallback route when `Topic` is unset |

Set `PublicationTarget` on `OutboxEnqueueMetadata` when enqueueing if each event type routes differently:

```csharp
OutboxEnqueueMetadata.Immediate with
{
    Target = new PublicationTarget.Topic("orders.order-submitted")
}
```

`PublicationTarget.Topic`, `PublicationTarget.Exchange`, and `PublicationTarget.Queue` each store their name on the envelope topic column. `PublicationTarget.ContractDefault.Instance` carries no name of its own, so routing falls back to the contract name. The dispatcher resolves the route from the first of these that applies:

1. The tenant routing strategy, when one is registered.
2. A configured `ResolveRoute` delegate.
3. The topic.
4. The contract name.

The AMQP publisher sends the destination as the exchange with the route as the routing key.

## Wire Format

The message body is the persisted JSON payload. Transport headers carry `litebus-message-id`, `litebus-contract-name`, `litebus-contract-version`, and optional correlation metadata.

## Failure Behavior

Publish failures propagate to `PipelinedOutboxProcessor`. The processor records retry visibility or dead-letter state. Consumers must be idempotent.

See [AMQP Transport](amqp.md).
