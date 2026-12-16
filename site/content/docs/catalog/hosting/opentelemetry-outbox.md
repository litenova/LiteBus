# Outbox OpenTelemetry Registration

## Header

- **ID**: `hosting.opentelemetry-outbox`
- **Name**: Outbox OpenTelemetry registration
- **Maturity**: GA
- **Summary**: Registers outbox activity source and meter names on OpenTelemetry builder pipelines.

## What It Does

`LiteBus.Outbox.Extensions.OpenTelemetry` exposes registration helpers:

- `AddLiteBusOutboxInstrumentation()` for tracing
- `AddLiteBusOutboxMetrics()` for metrics

These methods subscribe to public constants from `LiteBusOutboxTelemetry`.

## Public Surface

### Registration

- `TracerProviderBuilder AddLiteBusOutboxInstrumentation(this TracerProviderBuilder builder)`
- `MeterProviderBuilder AddLiteBusOutboxMetrics(this MeterProviderBuilder builder)`

### Consumer Contracts

- `LiteBusOutboxTelemetry.ActivitySourceName` (`LiteBus.Outbox`)
- `LiteBusOutboxTelemetry.MeterName` (`LiteBus.Outbox`)
- `LiteBusOutboxTelemetry.QueueDepthInstrumentName` (`litebus.outbox.queue.depth`)
- `LiteBusOutboxTelemetry.ProcessorStateInstrumentName` (`litebus.outbox.processor.state`)
- `LiteBusOutboxTelemetry.QueueStatusAttributeName` (`litebus.outbox.status`)
- `LiteBusOutboxTelemetry.ProcessorLeaseLostInstrumentName` (`litebus.outbox.processor.lease_lost`)
- `LiteBusOutboxTelemetry.ProcessorPersistSkippedInstrumentName` (`litebus.outbox.processor.persist_skipped`)
- `LiteBusOutboxTelemetry.CleanupErrorInstrumentName` (`litebus.outbox.cleanup.errors`)
- `LiteBusOutboxTelemetry.ProcessorDispatchDurationInstrumentName` (`litebus.outbox.processor.dispatch_duration`)
- `LiteBusOutboxTelemetry.ProcessorLeasesAcquiredInstrumentName` (`litebus.outbox.processor.leases_acquired`)
- `LiteBusOutboxTelemetry.ProcessorPersistRejectedInstrumentName` (`litebus.outbox.processor.persist_rejected`)
- `LiteBusOutboxTelemetry.DiagnosticsUnavailableInstrumentName` (`litebus.outbox.diagnostics.unavailable`)
- `LiteBusOutboxTelemetry.ProcessorPersistFailedInstrumentName` (`litebus.outbox.processor.persist_failed`)
- `LiteBusOutboxTelemetry.ImmediateDispatchCountInstrumentName` (`litebus.outbox.immediate_dispatch.count`)
- `LiteBusOutboxTelemetry.ImmediateDispatchDurationInstrumentName` (`litebus.outbox.immediate_dispatch.duration`)
- `LiteBusOutboxTelemetry.ImmediateDispatchOutcomeAttributeName` (`litebus.outbox.immediate_dispatch.outcome`)
- `LiteBusOutboxTelemetry.ImmediateDispatchSkippedScheduledInstrumentName` (`litebus.outbox.immediate_dispatch.skipped_scheduled`)
- `LiteBusOutboxTelemetry.ImmediateDispatchContractAttributeName` (`litebus.contract.name`)
- `LiteBusOutboxTelemetry.ReactionRetryInstrumentName` (`litebus.outbox.reaction_retry.retries`)
- `LiteBusOutboxTelemetry.ReactionRetryExhaustedInstrumentName` (`litebus.outbox.reaction_retry.exhausted`)

## Packages

- `LiteBus.Outbox.Extensions.OpenTelemetry`

## Requires

- OpenTelemetry SDK builder pipeline in the application host

## Invariants

- The extension methods reject null builders.
- Meter and activity source names are stable contract values.

## Non-Goals

- Exporter registration and configuration.

## Observability

These methods register the outbox source and meter only. Instrument emission happens in the outbox runtime package.

## Test Coverage

### Covered Use Cases

#### `LiteBusOutboxOpenTelemetryIntegrationTests.TelemetryConstants_ShouldExposeStableConsumerContractNames`

- **Use case**: stable outbox telemetry constant names
- **Test kind**: Integration
- **Description**: checks the public outbox telemetry constants
- **Behavior**: reads `ActivitySourceName` and `MeterName`
- **Expected outcome**: values match expected constants
- **Remarks**: `tests/LiteBus.Extensions.IntegrationTests/OpenTelemetry/LiteBusOutboxOpenTelemetryIntegrationTests.cs`

#### `LiteBusOutboxOpenTelemetryIntegrationTests.AddLiteBusOutboxInstrumentation_ShouldSubscribePublicActivitySourceName`

- **Use case**: tracing registration scope for outbox source
- **Test kind**: Integration
- **Description**: builds the tracer provider with outbox instrumentation
- **Behavior**: starts activity from the outbox source and an unrelated source
- **Expected outcome**: outbox activity is captured, unrelated is ignored
- **Remarks**: `tests/LiteBus.Extensions.IntegrationTests/OpenTelemetry/LiteBusOutboxOpenTelemetryIntegrationTests.cs`

#### `LiteBusOutboxOpenTelemetryIntegrationTests.AddLiteBusOutboxMetrics_ShouldSubscribePublicMeterName`

- **Use case**: outbox meter registration scope
- **Test kind**: Integration
- **Description**: builds the meter provider with the outbox metrics extension
- **Behavior**: emits one counter from the outbox meter
- **Expected outcome**: listener observes outbox meter
- **Remarks**: `tests/LiteBus.Extensions.IntegrationTests/OpenTelemetry/LiteBusOutboxOpenTelemetryIntegrationTests.cs`

### Untested Use Cases

| Gap | Priority | Notes |
| --- | --- | --- |
| End-to-end exporter payload format for outbox telemetry | Low | The export pipeline is application-owned. |

### Out-of-Scope Use Cases

- Managed dashboard packaging.

## References

- [Hosted services](../../architecture/hosted-services.md)
- [Architecture](../../architecture/README.md)
