# Inbox OpenTelemetry Registration

## Header

- **ID**: `hosting.opentelemetry-inbox`
- **Name**: Inbox OpenTelemetry registration
- **Maturity**: GA
- **Summary**: Registers inbox activity source and meter names on OpenTelemetry builder pipelines.

## What It Does

`LiteBus.Inbox.Extensions.OpenTelemetry` provides registration helpers:

- `AddLiteBusInboxInstrumentation()` for tracing
- `AddLiteBusInboxMetrics()` for metrics

These methods subscribe to public constants from `LiteBusInboxTelemetry`.

## Public Surface

### Registration

- `TracerProviderBuilder AddLiteBusInboxInstrumentation(this TracerProviderBuilder builder)`
- `MeterProviderBuilder AddLiteBusInboxMetrics(this MeterProviderBuilder builder)`

### Consumer Contracts

- `LiteBusInboxTelemetry.ActivitySourceName` (`LiteBus.Inbox`)
- `LiteBusInboxTelemetry.MeterName` (`LiteBus.Inbox`)
- `LiteBusInboxTelemetry.QueueDepthInstrumentName` (`litebus.inbox.queue.depth`)
- `LiteBusInboxTelemetry.ProcessorStateInstrumentName` (`litebus.inbox.processor.state`)
- `LiteBusInboxTelemetry.QueueStatusAttributeName` (`litebus.inbox.status`)
- `LiteBusInboxTelemetry.ProcessorLeaseLostInstrumentName` (`litebus.inbox.processor.lease_lost`)
- `LiteBusInboxTelemetry.ProcessorPersistSkippedInstrumentName` (`litebus.inbox.processor.persist_skipped`)
- `LiteBusInboxTelemetry.CleanupErrorInstrumentName` (`litebus.inbox.cleanup.errors`)
- `LiteBusInboxTelemetry.ProcessorDispatchDurationInstrumentName` (`litebus.inbox.processor.dispatch_duration`)
- `LiteBusInboxTelemetry.ProcessorLeasesAcquiredInstrumentName` (`litebus.inbox.processor.leases_acquired`)
- `LiteBusInboxTelemetry.ProcessorPersistRejectedInstrumentName` (`litebus.inbox.processor.persist_rejected`)
- `LiteBusInboxTelemetry.DiagnosticsUnavailableInstrumentName` (`litebus.inbox.diagnostics.unavailable`)
- `LiteBusInboxTelemetry.ProcessorPersistFailedInstrumentName` (`litebus.inbox.processor.persist_failed`)

## Packages

- `LiteBus.Inbox.Extensions.OpenTelemetry`

## Requires

- OpenTelemetry SDK builder pipeline in the application host

## Invariants

- The extension methods reject null builders.
- Metric and activity source names are stable consumer contracts.

## Non-Goals

- Exporter configuration.
- Dashboard assets.

## Observability

These methods register the inbox source and meter only. The inbox runtime components emit the actual instruments.

## Test Coverage

### Covered Use Cases

#### `LiteBusInboxOpenTelemetryIntegrationTests.TelemetryConstants_ShouldExposeStableConsumerContractNames`

- **Use case**: stable telemetry contract names
- **Test kind**: Integration
- **Description**: validates the public constants on the inbox telemetry type
- **Behavior**: reads constant values
- **Expected outcome**: source and meter names match expected stable values
- **Remarks**: `tests/LiteBus.Extensions.IntegrationTests/OpenTelemetry/LiteBusInboxOpenTelemetryIntegrationTests.cs`

#### `LiteBusInboxOpenTelemetryIntegrationTests.AddLiteBusInboxInstrumentation_ShouldSubscribePublicActivitySourceName`

- **Use case**: tracing registration scope
- **Test kind**: Integration
- **Description**: builds the tracer provider with the inbox instrumentation extension
- **Behavior**: starts activity from the inbox source and an unrelated source
- **Expected outcome**: inbox activity is captured, unrelated source activity is not
- **Remarks**: `tests/LiteBus.Extensions.IntegrationTests/OpenTelemetry/LiteBusInboxOpenTelemetryIntegrationTests.cs`

#### `LiteBusInboxOpenTelemetryIntegrationTests.AddLiteBusInboxMetrics_ShouldSubscribePublicMeterName`

- **Use case**: metrics registration scope
- **Test kind**: Integration
- **Description**: builds the meter provider with the inbox metrics extension and a meter listener
- **Behavior**: records an inbox metric from the inbox meter
- **Expected outcome**: listener observes inbox meter name
- **Remarks**: `tests/LiteBus.Extensions.IntegrationTests/OpenTelemetry/LiteBusInboxOpenTelemetryIntegrationTests.cs`

### Untested Use Cases

| Gap | Priority | Notes |
| --- | --- | --- |
| End-to-end exporter payload shape for inbox metrics and traces | Low | Exporters are application-owned and not tested in this repository. |

### Out-of-Scope Use Cases

- OTLP endpoint lifecycle and retention policy.

## References

- [Hosted services](../../architecture/hosted-services.md)
- [Architecture](../../architecture/README.md)
