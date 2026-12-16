# Ingress Background Consumer Loop

- **ID**: `ingress.transport-consumer`
- **Name**: Ingress Background Consumer Loop
- **Maturity**: GA
- **Summary**: The consumer subscribes to a transport destination, accepts deliveries into the inbox, and acknowledges or requeues broker messages.

## Purpose and Scope

`TransportInboxIngressConsumer` implements `IBackgroundService`. It starts `IMessageConsumer` with the destination, provider-neutral maximum-in-flight limit, and adapter-native receive settings from `TransportInboxIngressOptions`. The transport admission wrapper caps concurrent LiteBus handlers before the ingress handler accepts and acknowledges each delivery.

On accept failure, it applies `IngressAckPolicy`. It requeues through `ReturnToQueueAsync` when the policy allows, and discards through `DiscardAsync` otherwise. When store accept succeeds but broker ack fails, it records telemetry, logs, and requeues, so idempotent redelivery absorbs into the existing inbox row. When the ingress token is cancelled, the consumer rethrows before settlement, so the delivery stays unacknowledged and the broker redelivers it.

After a transport fault, the consumer waits `TransportInboxIngressHostOptions.RetryPollInterval` and restarts. Publisher circuit state is intentionally absent from this loop, so a failed outbound destination cannot pause inbound acceptance.

## Delivery Lifecycle

```mermaid
flowchart TD
  D[Delivery received] --> H[Handler accepts into inbox]
  H --> R{Accept succeeded?}
  R -- no --> P[Ack policy classification]
  P --> Q{Should requeue?}
  Q -- yes --> N[ReturnToQueueAsync]
  Q -- no --> X[DiscardAsync]
  R -- yes --> A[AcceptAsync broker ack]
  A --> K{Ack succeeded?}
  K -- yes --> C[Done]
  K -- no --> T[Record metric and log EventId 3004]
  T --> N
```

## Public Surface

| API | Role |
| --- | --- |
| `TransportInboxIngressConsumer` | `IBackgroundService` manifest loop |
| `TransportInboxIngressConsumer.ExecuteAsync(CancellationToken)` | Subscribe, accept, ack or requeue until shutdown |
| `IMessageConsumer.StartAsync(TransportConsumerOptions, handler, CancellationToken)` | Injected transport subscription |
| `TransportInboxIngressHostOptions` | `Enabled`, `RetryPollInterval` |
| `IngressAckPolicy.ShouldRequeue(Exception, bool)` | Requeue vs discard classification |

## Batch Mode Behavior

When `Safety.EnableBatchAccept` is true, the consumer:

- Buffers messages up to `Safety.BatchSize`.
- Flushes on threshold, timer (`BatchMaxWait`), or shutdown.
- Falls back to per-message accept on batch failure (`BatchAcceptFallback`, EventId 3006).
- Acknowledges each message separately after successful batch accept.

## Packages

- `LiteBus.Inbox.Ingress`

## Requires

- `ingress.transport-handler`
- `ingress.ack-policy`
- `ingress.host-loop`
- `transport.publish-consume-contracts` (broker adapter)

## Invariants

- Ack follows successful inbox accept (accept-then-ack ordering).
- Ack failure after accept requeues. Broker-scoped idempotency prevents duplicate rows when stable delivery ids exist.
- On cancellation, the consumer rethrows before settlement and leaves the delivery unacknowledged.
- When `TransportInboxIngressHostOptions.Enabled` is false, the consumer loop exits immediately.
- When batch accept is enabled, partial batch buffers flush on stop, on the timer, or at `Safety.BatchSize`.
- `Safety.MaxInFlightMessages` limits LiteBus callback work independently of AMQP or Azure prefetch, SQS receive size, and Azure processor concurrency.
- The enforced `Safety.MaxInFlightMessages` bound is the configured value on AMQP ingress. It is 1 on Kafka, AWS SQS, and in-memory ingress. On Azure Service Bus, it is the lower of that value and `MaxConcurrentCalls`.
- The consumer restart loop treats transport faults as retryable host-loop failures and logs EventId 3002.

## Non-Goals

- Competing consumer load balancing policy (broker-defined).
- Exactly-once broker semantics (at-least-once with idempotent accept).
- Inbox processor leasing or dispatch.

## Observability

### Metrics (Inbox Meter)

| Instrument | Type | Constant | When incremented |
| --- | --- | --- | --- |
| `ingress.ack_failed_after_accept` | Counter | `LiteBusInboxIngressTelemetry.AckFailedAfterAcceptInstrumentName` | `TransportMessage.AcceptAsync` throws after `IInbox` accept succeeded |

The meter is `LiteBus.Inbox` (`LiteBusInboxIngressTelemetry.MeterName`). The recording call is `TransportInboxIngressTelemetry.RecordAckFailedAfterAccept()`. Register the meter with `AddLiteBusInboxMetrics()`.

On ack failure after accept, the consumer also calls `ReturnToQueueAsync` so idempotent redelivery absorbs into the existing inbox row.

### Tracing

`TransportConsumerHandlerInvoker` starts one `process {destination}` activity per delivery, covering the ingress handler and its requeue policy.

### Structured Logs

| EventId | Level | Delegate | When logged |
| --- | --- | --- | --- |
| 3002 | Warning | `TransportInboxIngressLogMessages.IngressRestarting` | Transport fault, with loop restart after `RetryPollInterval` |
| 3003 | Error | `TransportInboxIngressLogMessages.BatchFlushFailed` | Timed batch flush throws (`ingress.batch-accept`) |
| 3004 | Error | `TransportInboxIngressLogMessages.AckFailedAfterAccept` | Broker ack fails after store accept |
| 3005 | Warning | `TransportInboxIngressLogMessages.DeliveryDiscardedAfterAcceptFailure` | Delivery discarded after a non-requeue acceptance failure |
| 3006 | Warning | `TransportInboxIngressLogMessages.BatchAcceptFallback` | Batch accept fails, with fallback to per-message acceptance |

### Transport Recovery

Consumer adapters use broker SDK recovery and the supervised restart loop. AMQP connection creation has a connection-specific breaker because the adapter owns one shared physical connection. Publisher breakers remain scoped by outbound destination, and ingress does not update them.

## Test Coverage

### Covered

| Test method | Project |
| --- | --- |
| `HandleDeliveryAsync_WhenAcceptSucceeds_ShouldAcknowledge` | `LiteBus.Inbox.UnitTests` (`Ingress/`) |
| `HandleDeliveryAsync_WhenStorageFull_ShouldDiscardWithoutRequeue` | `LiteBus.Inbox.UnitTests` (`Ingress/`) |
| `HandleDeliveryAsync_WhenTransientFailureAndRequeueEnabled_ShouldReturnToQueue` | `LiteBus.Inbox.UnitTests` (`Ingress/`) |
| `HandleDeliveryAsync_WhenAuthorizationRejects_ShouldDiscardWithoutAccept` | `LiteBus.Inbox.UnitTests` (`Ingress/`) |
| `HandleDeliveryAsync_WhenAckFailsAfterAccept_ShouldNotDiscard` (includes counter assertion) | `LiteBus.Inbox.UnitTests` (`Ingress/`) |
| `HandleDeliveryAsync_WhenAcceptCancelled_ShouldPropagateWithoutSettling` | `LiteBus.Inbox.UnitTests` (`Ingress/`) |
| `BatchAccept_WhenBufferFull_ShouldBlockUntilFlushCompletes` | `LiteBus.Inbox.UnitTests` (`Ingress/`) |
| `BatchAccept_WhenOneDeliveryFails_ShouldAcknowledgeSuccessfulDeliveriesOnly` | `LiteBus.Inbox.UnitTests` (`Ingress/`) |
| `BatchAccept_ShouldFlushPartialBatchAfterBatchMaxWait` | `LiteBus.Inbox.UnitTests` (`Ingress/`) |
| `EnableBatchAccept_AtBatchSize_ShouldFlushAllMessages` | `LiteBus.Durable.IntegrationTests` (`Ingress/Amqp/`) |
| `EnableBatchAccept_BeforeBatchSize_ShouldFlushAfterBatchMaxWait` | `LiteBus.Durable.IntegrationTests` (`Ingress/Amqp/`) |
| `CreateBoundedHandler_WithThreeConcurrentCalls_ShouldAdmitConfiguredMaximum` | `LiteBus.Transport.UnitTests` |
| `UnknownContract_ShouldNackWithoutRequeueAndSkipStore` | `LiteBus.Durable.IntegrationTests` (`Ingress/Amqp/`) |
| `InvalidJson_ShouldNackWithoutRequeueAndSkipStore` | `LiteBus.Durable.IntegrationTests` (`Ingress/Amqp/`) |
| `StoreFull_ShouldNackWithoutRequeueWhenCapacityExceeded` | `LiteBus.Durable.IntegrationTests` (`Ingress/Amqp/`) |
| `RequeueEnabled_WithTransientStoreFailure_ShouldEventuallyAccept` | `LiteBus.Durable.IntegrationTests` (`Ingress/Amqp/`, `Ingress/AzureServiceBus/`, `Ingress/AwsSqs/`, `Ingress/InMemory/`) |
| `RequeueDisabled_WithPoisonMessage_ShouldDrainQueue` | `LiteBus.Durable.IntegrationTests` (`Ingress/AwsSqs/`, `Ingress/InMemory/`) |
| `TransientAcceptFailure_ShouldRedeliverSameOffsetWithoutRestart` | `LiteBus.Durable.IntegrationTests` (`Ingress/Kafka/`) |
| `UseInMemoryIngress_ShouldAcceptProcessAndDispatchCommand` | `LiteBus.Durable.IntegrationTests` (`Ingress/InMemory/`) |
| `GenericHost_WhenUnrelatedPublisherCircuitIsOpen_ShouldKeepIngressAndHealthyDispatchRunning` | `LiteBus.Durable.IntegrationTests` (`Ingress/InMemory/`) |

End-to-end tests assert manifest registration of `TransportInboxIngressConsumer` (`PublishThroughRabbitMq_ShouldAcceptProcessAndDispatchCommand`, `PublishThroughKafka_ShouldAcceptProcessAndDispatchCommand`, `PublishThroughServiceBus_ShouldAcceptProcessAndDispatchCommand`, `PublishThroughSqs_ShouldAcceptProcessAndDispatchCommand`, `PublishThroughRabbitMq_ShouldStoreInPostgreSqlAndDispatchCommand`).

### Untested

- Consumer restart after a transport fault using `RetryPollInterval`.
- The loop being skipped at runtime when `TransportInboxIngressHostOptions.Enabled = false`.
- Assertion of EventId 3005 (`DeliveryDiscardedAfterAcceptFailure`) in broker integration suites.
- Assertion of EventId 3006 (`BatchAcceptFallback`) under batch fault injection.

### Out-of-Scope

- Competing consumer load balancing policy (broker-defined).
- Exactly-once broker semantics.
- Inbox processor leasing or dispatch.

## References

- [Inbox: Ingress](../../reliable-messaging/inbox.md)
- [Reliable messaging semantics](../../reliable-messaging/semantics.md)
- [Hosted services](../../architecture/hosted-services.md)
