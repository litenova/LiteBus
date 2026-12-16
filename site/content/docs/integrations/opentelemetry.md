# OpenTelemetry

LiteBus ships one OpenTelemetry package per axis, and each package registers instrumentation, metrics, or both on the `TracerProviderBuilder` and `MeterProviderBuilder` the application already configures. This page indexes the packages and their registration methods. The catalog hosting pages document each registration in detail.

## Packages

| Package | Registration methods | Detail |
| --- | --- | --- |
| `LiteBus.Messaging.Extensions.OpenTelemetry` | `AddLiteBusMediationInstrumentation`, `AddLiteBusMediationMetrics` | [Mediation OpenTelemetry Registration](../catalog/hosting/opentelemetry-mediation.md) |
| `LiteBus.Inbox.Extensions.OpenTelemetry` | `AddLiteBusInboxInstrumentation`, `AddLiteBusInboxMetrics` | [Inbox OpenTelemetry Registration](../catalog/hosting/opentelemetry-inbox.md) |
| `LiteBus.Outbox.Extensions.OpenTelemetry` | `AddLiteBusOutboxInstrumentation`, `AddLiteBusOutboxMetrics` | [Outbox OpenTelemetry Registration](../catalog/hosting/opentelemetry-outbox.md) |
| `LiteBus.Transport.Extensions.OpenTelemetry` | `AddLiteBusTransportInstrumentation`, `AddLiteBusTransportMetrics` | [Transport OpenTelemetry Registration](../catalog/hosting/opentelemetry-transport.md) |
| `LiteBus.Transport.Amqp.Extensions.OpenTelemetry` | `AddLiteBusAmqpMetrics` (metrics only) | [AMQP Transport](amqp.md) |
| `LiteBus.Saga.Extensions.OpenTelemetry` | `AddLiteBusSagaInstrumentation`, `AddLiteBusSagaMetrics` | [Saga OpenTelemetry](../catalog/saga/opentelemetry.md) |
| `LiteBus.Auditing.Extensions.OpenTelemetry` | `AddLiteBusAuditingMetrics` (metrics only) | [Auditing](../concepts/auditing.md) |

Instrumentation methods extend `TracerProviderBuilder` and metrics methods extend `MeterProviderBuilder`, so each package is installed only on hosts that emit that signal. Install only the packages for the axes the host composes.

## Register

```csharp
services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddLiteBusMediationInstrumentation())
    .WithMetrics(metrics => metrics.AddLiteBusMediationMetrics());
```

Add the AMQP metrics registration on hosts that publish through AMQP:

```csharp
services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics.AddLiteBusAmqpMetrics());
```

## Related Docs

- [Mediation OpenTelemetry Registration](../catalog/hosting/opentelemetry-mediation.md)
- [Transport OpenTelemetry Registration](../catalog/hosting/opentelemetry-transport.md)
- [AMQP Transport](amqp.md)
- [Dependency Graph](../architecture/dependency-graph.md)
