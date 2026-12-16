# Inbox Ingress Registration

- **ID**: `ingress.registration`
- **Name**: Inbox ingress registration
- **Maturity**: GA
- **Summary**: This capability registers broker-specific ingress as an inbox child module through `Use*Ingress` extensions on `InboxModuleBuilder`.

## Purpose and Scope

Ingress adapters implement `IInboxIngressModule` and register through `InboxModuleBuilder.RegisterIngress`. Each `Use*Ingress` extension adds an ingress child. The child maps broker-specific options into shared `TransportInboxIngressOptions`, registers `TransportInboxIngressHandler`, and optionally registers `TransportInboxIngressConsumer` as a manifest background service. Broker connectivity is registered separately through a root `Add*Transport(...)` extension.

## Registration Flow

```mermaid
flowchart TD
  R[App calls Add*Transport at root] --> G[Complete module graph]
  U[App calls Use*Ingress] --> C[Inbox child module added]
  C --> G
  G --> D{Required transport present?}
  D -- no --> E[Compose-time LiteBusConfigurationException]
  D -- yes --> B[Ingress module Build]
  B --> V{Destination configured?}
  V -- no --> E[Compose-time LiteBusConfigurationException]
  V -- yes --> S[Register shared ingress services]
  S --> H{Consumer enabled?}
  H -- yes --> M[Register TransportInboxIngressConsumer in manifest]
  H -- no --> N[Handler-only mode]
```

## Public Surface

| API | Package |
| --- | --- |
| `InboxModuleBuilder.RegisterIngress(IInboxIngressModule)` | `LiteBus.Inbox` |
| `IInboxIngressModule` | `LiteBus.Inbox.Abstractions` |
| `UseAmqpIngress(Action<AmqpInboxIngressModuleBuilder>)` | `LiteBus.Inbox.Ingress.Amqp` |
| `UseKafkaIngress(Action<KafkaInboxIngressModuleBuilder>)` | `LiteBus.Inbox.Ingress.Kafka` |
| `UseAzureServiceBusIngress(Action<AzureServiceBusInboxIngressModuleBuilder>)` | `LiteBus.Inbox.Ingress.AzureServiceBus` |
| `UseAwsSqsIngress(Action<AwsSqsInboxIngressModuleBuilder>)` | `LiteBus.Inbox.Ingress.AwsSqs` |
| `UseInMemoryIngress(Action<InMemoryInboxIngressModuleBuilder>)` | `LiteBus.Inbox.Ingress.InMemory` |

Every builder exposes a `HostOptions` property; the Kafka builder also exposes `ConfigureHost(...)` as a convenience over it. Builders also expose `UseOptions` and `DisableIngressConsumer()`. Every ingress module registers the same shared services: `TransportInboxIngressHandler`, `TransportInboxIngressOptions`, and optionally `TransportInboxIngressConsumer` as a manifest background service.

## Broker Registration Matrix

| Broker | Required ingress option members | Required root transport | Additional ingress options mapped |
| --- | --- | --- | --- |
| AMQP | `QueueName` | `AddAmqpTransport(...)` | `PrefetchCount`, `DeclareQueue`, `DurableQueue`, `RequeueOnFailure` |
| Kafka | `Destination` | `AddKafkaTransport(...)` | None beyond shared safety and requeue |
| AWS SQS | `Destination` | `AddAwsSqsTransport(...)` | `ReceiveBatchSize`, `RequeueOnFailure` |
| Azure Service Bus | `Destination` | `AddAzureServiceBusTransport(...)` | `SubscriptionName`, `PrefetchCount`, `MaxConcurrentCalls`, `RequeueOnFailure` |
| InMemory | `Destination` | `AddInMemoryTransport()` | None beyond shared safety and requeue |

## Packages

- `LiteBus.Inbox` and `LiteBus.Inbox.Abstractions`
- `LiteBus.Inbox.Ingress.*` (one broker package per integration)
- Matching `LiteBus.Transport.*` package

## Requires

- `durable-core.inbox-acceptance` (inbox core and storage, documented in the durable-core catalog)
- Matching root `transport.*` consumer
- Registered message contracts for the payloads ingress deserializes (`runtime.contract-registry` or explicit `Contracts.Register`)

## Invariants

- Ingress registers inside `AddInbox`, not as a top-level module shortcut.
- Duplicate registration of the same module type throws at compose time (composite module rules).
- Each process has one explicit root transport registration. Ingress does not select or bootstrap a broker.
- Ingress accepts through `IInbox`, not `ITransactionalInbox` (no ambient transaction at the broker edge).
- Compose-time destination validation happens before any background service registration.

## Non-Goals

- Registering ingress without inbox storage (accept has nowhere to persist).
- Kitchen-sink transport registration that pulls every broker SDK.
- Outbox or event ingress (outbox uses dispatch, not ingress).

## Observability

Ingress registration does not define new instruments. The root transport module owns transport metrics registration.

| Kind | Name | When emitted | Registration |
| --- | --- | --- | --- |
| Gauge | `litebus.transport.circuit_breaker.open` | At least one publisher circuit is open or half-open | `AddLiteBusTransportMetrics()` or broker OpenTelemetry package |
| Gauge | `litebus.transport.circuit_breaker.failure_count` | Current failures summed across publisher circuits | Same as above |
| Tag | `litebus.transport.broker` | `amqp`, `kafka`, `sqs`, `azure_service_bus`, `inmemory` | on breaker gauges |

The `ingress.transport-consumer` records the `ingress.ack_failed_after_accept` counter at runtime, not at registration. See `ingress.telemetry`.

Registration emits no activities or log events. Consumer restart and ack-failure logs come from `TransportInboxIngressConsumer` at runtime.

## Test Coverage

### Covered

| Test method | Project |
| --- | --- |
| `UseAmqpIngress_WithEnabledIngressConsumer_ShouldRegisterConsumerInManifest` | `LiteBus.Inbox.UnitTests` (`Ingress/Amqp/`) |
| `UseAmqpIngress_WithDisabledIngressConsumer_ShouldOmitConsumerFromManifest` | `LiteBus.Inbox.UnitTests` (`Ingress/Amqp/`) |
| `InboxIngressExtensions_ShouldRegisterIngressServices` | `LiteBus.Durable.IntegrationTests` (`Registration/`) |
| `DisableIngressConsumer_ShouldNotRegisterIngressHostedService` | `LiteBus.Storage.IntegrationTests` (`PostgreSql/`) |
| `UseInMemoryIngress_ShouldAcceptProcessAndDispatchCommand` | `LiteBus.Durable.IntegrationTests` (`Ingress/InMemory/`) |

### Untested

- Duplicate registration of the same ingress module type throws at compose time.
- Compose-time validation when `QueueName` or `Destination` is empty.
- Direct advanced registration of an ingress child without its required transport graph node.
- Registration conflict behavior when more than one broker module is configured in the same inbox module.

### Out-of-Scope

- Top-level `IModuleRegistry` shortcuts that bypass `InboxModuleBuilder`.
- Registering ingress without inbox storage.
- Kitchen-sink transport registration across every broker SDK.

## References

- [Inbox: Ingress](../../reliable-messaging/inbox.md)
- [Dependency graph](../../architecture/dependency-graph.md)
- [Cookbook: AMQP inbox ingress](../../getting-started/cookbook.md)
