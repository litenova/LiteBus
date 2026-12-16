# Publish and Consume Contracts

- **ID**: `transport.publish-consume-contracts`
- **Name**: Publish and consume contracts
- **Maturity**: GA
- **Summary**: Broker-neutral API contract for publishing messages and running consumer loops.

## What It Does

Transport adapters implement:

- `ITransportPublisher`, which publishes outbound messages described by `TransportPublishRequest`
- `IMessageConsumer`, which runs inbound consume loops driven by `TransportConsumerOptions` and delivers each message to a `TransportMessage` handler

These abstractions isolate dispatch and ingress from broker SDK APIs.

## Public Surface

### Core Contracts

| Type | Member | Role |
| --- | --- | --- |
| `ITransportPublisher` | `PublishAsync(TransportPublishRequest, CancellationToken)` | Publish one message |
| `IMessageConsumer` | `StartAsync(TransportConsumerOptions, handler, CancellationToken)` | Start consume loop |
| `IMessageConsumer` | `StopAsync(CancellationToken)` | Request stop |
| `IMessageConsumer` | `WaitUntilStoppedAsync(CancellationToken)` | Await full shutdown |
| `IMessageConsumer` | `IAsyncDisposable` | Async release |

### Publish Request Model

| Property | Type | Purpose |
| --- | --- | --- |
| `Destination` | `string` | Broker destination target |
| `Route` | `string?` | Broker route key or topic hint |
| `Body` | `ReadOnlyMemory<byte>` | Payload bytes |
| `Headers` | `IReadOnlyDictionary<string, object?>?` | Application headers |
| `ContentType` | `string` | Content type hint, default `application/json` |
| `ContentEncoding` | `string?` | Content encoding hint |
| `Persistent` | `bool` | Publish durability hint, default `true` |
| `Mandatory` | `bool` | Mandatory delivery hint, default `true` |
| `MessageId` | `string?` | Message id property |
| `CorrelationId` | `string?` | Correlation id property |
| `MessageGroupId` | `string?` | FIFO message group identifier for brokers with ordered groups |
| `DeduplicationKey` | `string?` | Deduplication key for brokers with content-based deduplication |

### Consumer Options Model

| Property | Type | Purpose |
| --- | --- | --- |
| `Destination` | `string` | Queue, topic, or destination name |
| `SubscriptionName` | `string?` | Named subscription for topic-based brokers |
| `MaxInFlightMessages` | `int` | Requested cap on concurrent LiteBus handler calls, default 32. AMQP applies the configured bound through a semaphore. Kafka, AWS SQS, and in-memory deliver sequentially, so their effective bound is 1. Azure Service Bus applies the lower of this value and `MaxConcurrentCalls` |
| `PrefetchCount` | `int` | Native RabbitMQ or Azure Service Bus prefetch, default 0, which maps to the broker-native unlimited prefetch window on AMQP. Set an explicit bound for large backlogs |
| `ReceiveBatchSize` | `int` | Messages requested per SQS receive call, default 1 and valid from 1 through 10 |
| `MaxConcurrentCalls` | `int?` | Native Azure Service Bus callback concurrency |
| `DeclareDestination` | `bool` | Declare destination before consume (default `true`, honored by AMQP only) |
| `DurableDestination` | `bool` | Durable destination declaration (default `true`, honored by AMQP only) |
| `Exclusive` | `bool` | Exclusive subscription for this connection (default `false`, honored by AMQP only) |
| `ConsumerTag` | `string?` | Client-assigned consumer tag (default `null`, meaning the broker assigns one, honored by AMQP only) |
| `DestinationArguments` | `IReadOnlyDictionary<string, object?>?` | Broker-specific destination args (honored by AMQP only) |

### Transport Message Model

| Property | Type | Purpose |
| --- | --- | --- |
| `MessagingSystem` | `string?` | OpenTelemetry messaging system identifier |
| `Body` | `ReadOnlyMemory<byte>` (required) | Delivery body |
| `Headers` | `IReadOnlyDictionary<string, object?>` (required) | Application headers |
| `Destination` | `string?` | Primary destination the message was published to |
| `Route` | `string?` | Route within the destination |
| `MessageId` | `string?` | Transport message identifier |
| `CorrelationId` | `string?` | Correlation identifier |
| `Redelivered` | `bool` | Whether the broker previously attempted delivery |
| `AckAsync` | `Func<CancellationToken, Task>` (required) | Delegate that acknowledges successful processing |
| `NackAsync` | `Func<bool, CancellationToken, Task>` (required) | Delegate that negative-acknowledges the delivery |

`MaxInFlightMessages` requests a cap on concurrent LiteBus delivery handlers for one subscription. The Kafka, AWS SQS, and in-memory adapters await each handler inside one sequential loop, so raising `MaxInFlightMessages` alone does not run handlers in parallel on those adapters. The AMQP adapter bounds concurrent delivery callbacks with the configured value. The Azure Service Bus adapter enforces the lower of `MaxInFlightMessages` and `MaxConcurrentCalls`, and `MaxConcurrentCalls` defaults to the SDK value of 1, so set both to run handlers concurrently.

Native broker controls stay separate because they regulate different resources. RabbitMQ prefetch limits unacknowledged deliveries. Azure prefetch fills a local cache while `MaxConcurrentCalls` controls processor callbacks. SQS `ReceiveBatchSize` sets `ReceiveMessageRequest.MaxNumberOfMessages`.

Which adapter honors which option:

| Option | AMQP | Kafka | AWS SQS | Azure Service Bus | InMemory |
| --- | --- | --- | --- | --- | --- |
| `Destination` | Queue | Topic | Queue URL | Queue or topic | Destination name |
| `SubscriptionName` | Ignored | Ignored | Ignored | Topic subscription | Ignored |
| `PrefetchCount` | Consumer prefetch | Ignored | Ignored | Processor prefetch | Ignored |
| `ReceiveBatchSize` | Ignored | Ignored | Messages per receive (1-10) | Ignored | Ignored |
| `MaxConcurrentCalls` | Ignored | Ignored | Ignored | Processor callback concurrency | Ignored |
| `DeclareDestination`, `DurableDestination`, `Exclusive`, `ConsumerTag`, `DestinationArguments` | Queue declare and consume flags | Ignored | Ignored | Ignored | Ignored |

The in-memory adapter separately bounds queued and in-flight deliveries with `InMemoryTransportOptions.DestinationCapacity`. This is publisher backpressure, not consumer callback concurrency. A full destination waits asynchronously with `BoundedChannelFullMode.Wait`, and publish cancellation stops that capacity wait without dropping an admitted delivery.

The limits match the current provider contracts:

- [RabbitMQ consumer prefetch](https://www.rabbitmq.com/docs/consumer-prefetch) applies to unacknowledged deliveries and treats zero as unlimited.
- [Azure Service Bus processor options](https://learn.microsoft.com/en-us/dotnet/api/azure.messaging.servicebus.servicebusprocessoroptions?view=azure-dotnet) define prefetch and callback concurrency as separate properties.
- [AWS SDK for .NET v4 `ReceiveMessageRequest`](https://docs.aws.amazon.com/sdkfornet/v4/apidocs/items/SQS/TReceiveMessageRequest.html) permits 1 through 10 messages per receive call and defaults to 1.
- [Confluent.Kafka .NET consumer guidance](https://docs.confluent.io/kafka-clients/dotnet/current/overview.html) describes one-record-at-a-time `Consume` calls over the client's background fetch queue, so LiteBus exposes no Kafka prefetch setting.
- [.NET channels guidance](https://learn.microsoft.com/en-us/dotnet/core/extensions/channels) defines `BoundedChannelFullMode.Wait` as waiting for capacity instead of dropping a write or an existing item.

## Packages

- `LiteBus.Transport.Abstractions`

## Requires

- None

## Invariants

- Contracts stay broker-neutral and do not reference SDK types.
- Handler acknowledgement stays explicit through `TransportMessage` methods. The handler must call `AcceptAsync`, `DiscardAsync`, or `ReturnToQueueAsync` before returning.
- A process holds one broker module registration (`transport.single-broker-registration`).
- Transport publishers registered as `ITransportPublisher` are singletons in all five adapters, so a dispatched envelope reuses its publisher while each subscription holds its own consumer. The typed `IAmqpPublisher` registration is transient, and consumers are transient.
- `StartAsync` returns a task that completes when the consume loop has been initiated. Startup and subscription failures surface through `WaitUntilStoppedAsync`. Transports that subscribe synchronously complete after the subscription is active.
- Calling `StartAsync` twice on one consumer instance throws `InvalidOperationException`.

## Non-Goals

- Durable inbox or outbox persistence semantics.
- Automatic message deserialization and handler binding.
- Multi-broker transaction support.

## Observability

- Tracing uses the shared source and span names (`transport.tracing`).
- Circuit-breaker metrics attach at the adapter modules (`transport.metrics`).

## Test Coverage

### Covered

| Test method | Project |
| --- | --- |
| `CanonicalHeaders_ShouldUseStableWireNames` | `LiteBus.Transport.UnitTests` |
| `PublishAsync_ThenConsume_AcknowledgesMessage` | `LiteBus.Transport.IntegrationTests` (`Amqp/`) |
| `StopAsync_AfterStart_PreventsFurtherDeliveries` | `LiteBus.Transport.IntegrationTests` (`Amqp/`) |
| `PublishAndConsume_ShouldDeliverMessageToConsumer` | `LiteBus.Transport.UnitTests` (`InMemory/`) |
| `PublishThroughKafka_ShouldAcceptProcessAndDispatchCommand` | `LiteBus.Durable.IntegrationTests` (`Ingress/Kafka/`) |
| `PublishThroughSqs_ShouldAcceptProcessAndDispatchCommand` | `LiteBus.Durable.IntegrationTests` (`Ingress/AwsSqs/`) |
| `PublishThroughServiceBus_ShouldAcceptProcessAndDispatchCommand` | `LiteBus.Durable.IntegrationTests` (`Ingress/AzureServiceBus/`) |
| `CreateBoundedHandler_WithThreeConcurrentCalls_ShouldAdmitConfiguredMaximum` | `LiteBus.Transport.UnitTests` |
| `InboxIngressOptions_ShouldPreserveSafetyAndNativeConsumerSettings` | `LiteBus.Durable.IntegrationTests` (`Registration/`) |

### Untested

- `WaitUntilStoppedAsync` semantics across all adapters.
- `IAsyncDisposable` behavior after partial startup failure.
- Adapter-level behavior for `Mandatory` and `Persistent` hints.

### Out-of-Scope

- Durable storage semantics.
- Handler registration and contract resolution policy.

## References

- [manual-acknowledgement.md](manual-acknowledgement.md)
- [Architecture.md](../../architecture/README.md)
