# Saga OpenTelemetry

- **ID**: `saga.opentelemetry`
- **Name**: Saga OpenTelemetry
- **Maturity**: Extension
- **Summary**: A pipeline subscription to the saga activity source and meter, plus a diagnostic probe that reports stuck saga instances.

## What It Does

`LiteBus.Saga` publishes the activity source and meter name `LiteBus.Saga` on `LiteBusSagaTelemetry`, with stable names for five instruments and four attributes, and records them with saga and step spans. The processor hook records started once per new instance and completed on both completion paths inside the dispatch span. The orchestrator runner records started once per new orchestration, step completed per completed step, faulted per failed step attempt, held once per held pass with the first open step reason, and completed once per completed pass. `LiteBus.Saga.Extensions.OpenTelemetry` subscribes an OpenTelemetry pipeline to that source and meter and ships `SagaStuckInstancesDiagnosticCheck`, which reads through `ISagaStore.QueryAsync` and reports rows that stayed `Held` or `Running` longer than the configured age.

The package is framework-neutral about export. Add the source and meter to an OpenTelemetry pipeline:

```csharp
tracerProviderBuilder.AddLiteBusSagaInstrumentation();
meterProviderBuilder.AddLiteBusSagaMetrics();
```

| Instrument | Emitted when |
| --- | --- |
| `litebus.saga.started` | The hook or the runner creates a saga instance |
| `litebus.saga.step.completed` | The runner checkpoints a completed orchestration step |
| `litebus.saga.held` | The runner holds a pass with the first open step reason |
| `litebus.saga.completed` | The hook or the runner completes a saga instance |
| `litebus.saga.faulted` | The runner records a failed step attempt |

Attribute names are `litebus.saga.definition`, `litebus.saga.correlation`, `litebus.saga.step`, and `litebus.saga.reason`.

## Stuck-Instance Probe

`SagaStuckInstancesDiagnosticCheck` has the stable name `saga.stuck`. It queries the store twice: `Status = Held` and `Status = Running`, each limited by `Take`.

| Option | Default | Meaning |
| --- | --- | --- |
| `HeldAge` | 1 hour | How long a held row may wait for its wakeup before it is reported |
| `RunningAge` | 24 hours | How long a running row may go without progress before it is reported |
| `Take` | 100 | Maximum held rows and running rows each query reads |

The probe returns `Degraded` when at least one row exceeds its age, with the scanned counts, the stuck counts, the oldest ages, and up to ten instance identities per status. It returns `Healthy` when no row exceeds its age. It returns `Unhealthy` when no `ISagaStore` is registered, because it cannot inspect anything.

Register the probe on the host manifest, either from an application module with `configuration.RegisterDiagnosticCheck(typeof(SagaStuckInstancesDiagnosticCheck), SagaStuckInstancesDiagnosticCheck.CheckName)`, or with the Microsoft hosting adapter:

```csharp
services.RegisterDiagnosticChecks(
[
    new DiagnosticCheckDescriptor(
        typeof(SagaStuckInstancesDiagnosticCheck),
        SagaStuckInstancesDiagnosticCheck.CheckName)
]);
```

Register `SagaStuckInstancesOptions` in the container to change the ages or the row limit. Without a registration the probe uses the defaults.

## Public Surface

| Surface | Package | Role |
| --- | --- | --- |
| `LiteBusSagaTelemetry` | `LiteBus.Saga` | Activity source, meter, instrument, and attribute names |
| `AddLiteBusSagaInstrumentation()` | `LiteBus.Saga.Extensions.OpenTelemetry` | Adds the activity source to a tracer provider |
| `AddLiteBusSagaMetrics()` | `LiteBus.Saga.Extensions.OpenTelemetry` | Adds the meter to a meter provider |
| `SagaStuckInstancesDiagnosticCheck` | `LiteBus.Saga.Extensions.OpenTelemetry` | The `saga.stuck` diagnostic probe |
| `SagaStuckInstancesOptions` | `LiteBus.Saga.Extensions.OpenTelemetry` | Held age, running age, and per-query row limit |

## Packages

- `LiteBus.Saga.Extensions.OpenTelemetry`
- `OpenTelemetry` and the exporter the application chooses

## Requires

- `saga.store`, which supplies `ISagaStore` to the probe.
- `saga.orchestrator` or saga handlers, whose hook and runner passes emit the instruments.
- An OpenTelemetry tracer provider and meter provider in the host.

## Invariants

- The activity source name, meter name, instrument names, and attribute names are part of the consumer contract. Renaming or removing one is a breaking change.
- A recorder call with a blank identifier throws `ArgumentException` instead of emitting an incomplete tag set.
- The probe only reads through `ISagaStore.QueryAsync`, so it stays store-neutral.
- The probe reports `Degraded` when any scanned row exceeds its age, `Healthy` otherwise, and `Unhealthy` when no store is registered.
- A store failure is not caught by the probe. The diagnostic runner isolates a failing probe and reports it as unhealthy without affecting sibling probes.

## Non-Goals

- The package does not configure an exporter or a collector endpoint.
- The probe does not repair or resume stuck instances.

## Observability

The package is itself the observability surface for saga.

Use the following instead:

- Subscribe an exporter to `LiteBus.Saga` and alert on `litebus.saga.faulted` and `litebus.saga.held`.
- Register `SagaStuckInstancesDiagnosticCheck` to surface stuck rows in the host health report.
- Keep saga definition identifiers stable so dashboards and alerts survive deployments.

## References

- [Architecture](../../architecture/README.md)
- [orchestrator](orchestrator.md)
- [store](store.md)

## Test Coverage

### Covered Use Cases

#### `SagaTelemetryTests.RecordStarted_ShouldEmitStartedCounterWithSagaTags`

- **Use case**: The started counter carries the definition and correlation tags.
- **Test kind**: Unit
- **Description**: The test listens to the `LiteBus.Saga` meter and calls `RecordStarted`.
- **Behavior**: The recorder emits one counter measurement.
- **Expected outcome**: The instrument name and both tag values match the published constants.
- **Remarks**: `tests/LiteBus.Extensions.UnitTests/Saga/`.

#### `SagaTelemetryTests.StartSagaActivity_WhenListened_ShouldCarrySagaTags`

- **Use case**: A saga span carries the definition and correlation tags.
- **Test kind**: Unit
- **Description**: The test listens to the activity source and starts a saga activity.
- **Behavior**: `StartSagaActivity` stamps the tags from the published attribute names.
- **Expected outcome**: The activity has the expected name and tags.
- **Remarks**: `tests/LiteBus.Extensions.UnitTests/Saga/`.

#### `SagaTelemetryTests.RecordHeld_WhenReasonMissing_ShouldThrow`

- **Use case**: A recorder call with a blank reason fails instead of emitting an incomplete tag.
- **Test kind**: Unit
- **Description**: The test calls `RecordHeld` with a blank reason.
- **Behavior**: The recorder validates its arguments.
- **Expected outcome**: The call throws `ArgumentException`.
- **Remarks**: `tests/LiteBus.Extensions.UnitTests/Saga/`.

#### `SagaStuckInstancesDiagnosticCheckTests.CheckAsync_WhenHeldInstanceExceedsAge_ShouldReportDegraded`

- **Use case**: A held row older than `HeldAge` makes the probe report `Degraded`.
- **Test kind**: Unit
- **Description**: The test seeds a held row older than the configured age.
- **Behavior**: The probe queries held rows and compares their update time with the clock.
- **Expected outcome**: The result status is `Degraded` and the data names the held instance.
- **Remarks**: `tests/LiteBus.Extensions.UnitTests/Saga/`.

#### `SagaStuckInstancesDiagnosticCheckTests.CheckAsync_WhenOnlyCompletedInstancesAreOld_ShouldReportHealthy`

- **Use case**: Old completed rows are not reported as stuck.
- **Test kind**: Unit
- **Description**: The test seeds only old completed rows.
- **Behavior**: The probe scans held and running rows only.
- **Expected outcome**: The result status is `Healthy`.
- **Remarks**: `tests/LiteBus.Extensions.UnitTests/Saga/`.

#### `SagaStuckInstancesDiagnosticCheckTests.CheckAsync_WhenNoStoreRegistered_ShouldReportUnhealthy`

- **Use case**: A missing store is a configuration fault the probe reports.
- **Test kind**: Unit
- **Description**: The test builds the probe with a provider that has no `ISagaStore`.
- **Behavior**: The probe returns before querying anything.
- **Expected outcome**: The result status is `Unhealthy` and says no store is registered.
- **Remarks**: `tests/LiteBus.Extensions.UnitTests/Saga/`.

### Untested Use Cases

| Use case | Supported? | Gap | Suggested test kind | Priority |
| --- | --- | --- | --- | --- |
| `SagaStuckInstancesOptions` registered in the container overrides the defaults | Yes | The tests construct options directly | Unit | Low |

### Out-of-Scope Use Cases

- Exporter configuration.
- Repairing or resuming stuck rows.
