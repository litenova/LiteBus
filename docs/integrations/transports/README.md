# Broker Transports

Broker transports publish durable inbox and outbox envelopes to an external broker and accept broker messages back into the inbox. You register one broker transport at the root of a composition, then attach its dispatch adapter to a processor and its ingress adapter to the inbox.

Prerequisites: [Durable Inbox](../../durable-messaging/inbox.md) and [Transactional Outbox](../../durable-messaging/outbox.md) for the processor and store contracts that dispatch and ingress call.

## Why and When to Use

You use a broker transport when a leased envelope must leave the process, or when commands arrive from another service through a broker queue or topic instead of an HTTP call. The inbox and outbox stores still own acceptance, leasing, retries, and dead-letter state; the transport moves the stored bytes and settles the broker delivery after the store accepts or the peer receives them.

You do not use a broker transport for in-process handling. Dispatch to `ICommandMediator` or `IEventMediator` inside the same host needs no broker package, and the in-memory transport exists for local development and tests rather than cross-process delivery.

## Choose a Broker

| Broker | Dispatch and ingress | Settlement |
| --- | --- | --- |
| RabbitMQ and AMQP | Exchanges, queues, routing keys | `basic.ack` and `basic.nack` |
| Apache Kafka | Topics and consumer groups | Offset commit after accept |
| Amazon SQS | Standard and FIFO queues | Delete after accept |
| Azure Service Bus | Queues and topic subscriptions | Complete or abandon under peek-lock |
| In-Memory | Process-local destinations | Accept, discard, or requeue in memory |

Each broker ships as its own transport package plus one dispatch package per axis and one ingress package, so a Kafka-only service does not reference RabbitMQ, AWS, or Azure SDKs. The per-broker pages give the connection options, registration code, and failure behavior for that broker.

## One Transport per Composition

One composition hosts one transport. The first transport module claims the transport slot for the module configuration, and a second transport module fails composition with a `ModuleCompositionException` that names both modules. You register the transport once at the root with its `Add*Transport` method, and every dispatch and ingress adapter for that broker shares its publisher and consumer.

Register exactly one dispatcher per inbox and exactly one dispatcher per outbox. A second dispatcher registration on the same axis fails composition. In-process dispatch counts as a dispatcher, so you do not combine `UseInProcessDispatch()` with a broker dispatch on the same axis.

| Required or optional | Failure mode if omitted |
| --- | --- |
| Root transport module for the chosen broker | Composition rejects the dispatch or ingress adapter before any module builds |
| Storage adapter on each enabled axis | Composition fails when the processor has no store |
| One dispatcher on the inbox, when the inbox processor runs | Accepted rows never leave the store |
| One dispatcher on the outbox, when the outbox processor runs | Leased rows retry until they dead-letter |
| Ingress adapter, when commands arrive from a broker | Broker messages stay unsettled and redeliver |

## Shared Dispatch Options

Dispatch registers through a `Use*Dispatch` method on the inbox or outbox builder. The configuration action receives `TransportInboxDispatcherOptions` for the inbox or `TransportOutboxDispatcherOptions` for the outbox. Both types carry the same settings except `TenantRoutingStrategy`, which exists as an options property on the outbox only (inbox dispatch still uses an `ITenantRoutingStrategy` registered in dependency injection when present).

| Setting | Default | Notes |
| --- | --- | --- |
| `DefaultDestination` | `""` | Used when an envelope carries no destination |
| `ContentType` | `application/json` | Content type written to outbound messages |
| `Persistent` | `true` | Honored by AMQP; ignored by the other transports |
| `Mandatory` | `true` | AMQP fails unroutable publishes; other transports ignore it |
| `ResolveRoute` | `null` | Route delegate consulted before topic and contract name |
| `ValidatePayloadBeforeDispatch` | `false` | Deserializes the payload before publish when set |
| `TenantRoutingStrategy` | `null` | Outbox options property only; consulted before `ResolveRoute` |

`Persistent` and `Mandatory` keep one options shape across brokers. Only the AMQP publisher honors them: a persistent flag on delivery properties and a mandatory publish that fails with `AmqpMessageReturnedException` when the broker returns the message as unroutable. The Kafka, SQS, and Azure Service Bus publishers ignore both flags because their SDKs expose no per-message equivalent on publish.

## Shared Ingress Safety Options

Every ingress adapter exposes a `Safety` property of type `TransportInboxIngressSafetyOptions`. The defaults below apply to all five brokers, and you override them on the broker ingress options when a binding needs different limits.

| Setting | Default | Effect |
| --- | --- | --- |
| `MaxMessageBytes` | 4 MiB | Oversize bodies are rejected before deserialization |
| `RequireStableIdentity` | `true` | A stable broker delivery id is required |
| `TrustApplicationHeaders` | `false` | Application headers cannot override broker identity |
| `MaxInFlightMessages` | `32` | Requested bound; enforced bound varies by broker |
| `EnableBatchAccept` | `false` | Buffers deliveries and accepts them in batches |
| `BatchSize` | `10` | Buffered deliveries that trigger a batch flush |
| `BatchMaxWait` | 200 ms | Longest wait before a partial batch flushes |

The enforced `MaxInFlightMessages` bound differs by broker. AMQP enforces the configured value through a semaphore in the consumer. Azure Service Bus enforces the lower of the configured value and `MaxConcurrentCalls`, which defaults to the SDK value of 1 when unset. Kafka, SQS, and In-Memory run one ingress handler at a time, so their enforced bound is 1 regardless of the configured value.

With `TrustApplicationHeaders` at its default `false`, identity, idempotency, tenant, and visibility derive from the broker delivery and accepted messages are immediately visible. Correlation headers are always honored. Set `TrustApplicationHeaders` to `true` only on an authenticated broker binding whose publishers you trust to supply tenant and idempotency metadata. `AuthorizeDeliveryAsync` runs before deserialization on every delivery and can reject a delivery that tenant or contract policy forbids.

Oversize and poison deliveries (unknown contract, malformed payload) are never requeued, regardless of `RequeueOnFailure`. The ingress consumer settles each delivery at most once, so a handler that already settled and then throws does not settle a second time.

## Routing

The dispatcher resolves the route for one envelope in a fixed order. For outbox dispatch the order is the tenant routing strategy, then `ResolveRoute`, then the envelope `Topic`, then the contract name. For inbox dispatch the order is the registered `ITenantRoutingStrategy` (if any), then `ResolveRoute`, then the contract name. A configured delegate or strategy must return a non-empty route; an empty result fails the dispatch and the processor applies its retry or dead-letter policy.

`DefaultDestination` supplies the destination when the envelope carries no route of its own. What the destination and route mean on the wire is broker-specific: AMQP sends the destination as the exchange and the route as the routing key, Kafka sends the destination as the topic, SQS sends to the queue URL in the destination, and Azure Service Bus sends to the queue or topic in the destination. The per-broker pages state the mapping for each broker.

On dispatch, the envelope mapper copies durable metadata into transport headers with the canonical names from `TransportHeaders`, including `litebus-message-id`, `litebus-contract-name`, `litebus-contract-version`, `correlation-id`, and `litebus-idempotency-key`. On ingress, the adapter maps those headers back into accept metadata, subject to the `TrustApplicationHeaders` rule above.

## Circuit Breaker

Every transport publisher passes through a circuit breaker before it sends. The shared defaults in `TransportCircuitBreakerOptions` open the circuit after 5 consecutive failures for 30 seconds, and a failure threshold of 0 disables the breaker. While the circuit is open, publish calls fail with `TransportCircuitBreakerOpenException` and the processor records its normal retry visibility instead of sending.

AMQP exposes the settings on `AmqpConnectionOptions.CircuitBreaker` and copies them into the connection breaker and into one publisher circuit per exchange, or per queue route on the default exchange. The other transports use the shared defaults. Circuit state is exported on the `LiteBus.Transport` meter as `litebus.transport.circuit_breaker.open`, `litebus.transport.circuit_breaker.failure_count`, `litebus.transport.circuit_breaker.failure_recorded`, and `litebus.transport.circuit_breaker.opened`, tagged with `litebus.transport.broker` for the registered broker.

## Next

- [RabbitMQ and AMQP Transport](rabbitmq-amqp.md) -- configure AMQP connection recovery and queue-scoped idempotency.
- [Apache Kafka Transport](kafka.md) -- publish to topics and commit offsets after inbox acceptance.
- [Amazon SQS Transport](aws-sqs.md) -- use standard or FIFO queues with visibility-based requeue.
- [Azure Service Bus Transport](azure-service-bus.md) -- consume queues and topic subscriptions under peek-lock.
