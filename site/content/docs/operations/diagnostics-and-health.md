# Diagnostics, Health Checks, and Telemetry

Diagnostics report LiteBus readiness through probes collected on the host manifest at composition time. The ASP.NET Core package bridges those probes to health endpoints, and the OpenTelemetry packages export traces and metrics for each axis.

Prerequisites: a composed LiteBus application. See [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) for `AddLiteBus` registration.

## Why and When to Use

A host that reports ready before its store schema, broker connection, or audit trail works receives traffic it cannot process. Probes catch that mismatch at startup and on every health call, and meters show queue growth before users see delayed orders or payments. Register probes on every production host, and add a custom probe when readiness depends on your own schema, queue bound, or downstream dependency. Skip custom probes in local samples only, and keep `FailHealthWhenNoProbes` at `true` there if you want the same failure mode as production.

## Register a Probe

Each probe implements `IDiagnosticCheck` with a stable `Name` and a `CheckAsync(CancellationToken)` method that returns a `DiagnosticResult`. You register a probe with `AddDiagnosticCheck<TCheck>(string name)` on `InboxModuleBuilder` or `OutboxModuleBuilder`, and the name you pass must equal the probe `Name` property, because a mismatch reports unhealthy. `AddLiteBus` registers each probe implementation as a singleton, so you need no separate service registration for the probe type.

The example probe reads live outbox counts through `IOutboxManager.GetStatusCountsAsync` and reports degraded when pending payments wait beyond your bound:

```csharp
public sealed class OutboxBacklogCheck : IDiagnosticCheck
{
    private readonly IOutboxManager _manager;

    public OutboxBacklogCheck(IOutboxManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        _manager = manager;
    }

    public string Name => "payments.outbox.backlog";

    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var counts = await _manager.GetStatusCountsAsync(cancellationToken).ConfigureAwait(false);
        var pending = counts.TryGetValue(OutboxStatus.Pending, out var count) ? count : 0;

        return pending > 1000
            ? new DiagnosticResult(DiagnosticStatus.Degraded, "Outbox pending count exceeds 1000.")
            : new DiagnosticResult(DiagnosticStatus.Healthy, "Outbox backlog within bound.");
    }
}
```

Register the probe on the builder for the axis it inspects:

```csharp
outbox.AddDiagnosticCheck<OutboxBacklogCheck>("payments.outbox.backlog");
```

One implementation type under two names fails composition, and one name shared by two probe types fails it too. Do not register a library probe again under another name when your storage or transport package already registers it.

## Expose Health Through ASP.NET Core

`LiteBus.Extensions.Diagnostics.HealthChecks` adds manifest probes to the ASP.NET Core health check pipeline, and `GET /litebus/health` from `LiteBus.Extensions.AspNetCore` runs the same probes through `DiagnosticCheckRunner`. The runner executes probes with bounded parallelism, a timeout per probe, exception isolation, and caller cancellation, so one failing probe cannot block sibling results.

<!-- snippet-source: samples/LiteBus.Samples.Documentation/HealthCheckRegistrationSnippet.cs#health-check-registration -->
```csharp
services.AddHealthChecks().AddLiteBus(options =>
{
    options.FailHealthWhenNoProbes = true;
    options.DiagnosticChecks = new DiagnosticCheckRunOptions
    {
        Timeout = TimeSpan.FromSeconds(3),
        MaxParallelism = 4,
        RunTimeout = TimeSpan.FromSeconds(10)
    };
});
```

The Generic Host health registration carries the `litebus` and `ready` tags, so you can filter a readiness endpoint with the standard health-check predicate.

| Required or optional | Failure mode if omitted |
| --- | --- |
| `LiteBus.Extensions.Diagnostics.HealthChecks` package | No ASP.NET Core health check runs the manifest probes |
| At least one registered probe | Health reports degraded or unhealthy when `FailHealthWhenNoProbes` is `true` |
| Authentication for `/litebus/health` | Anonymous callers can read probe names and descriptions |

## Built-in Probes: Broker Connectivity

Root transport modules register these probes automatically when you compose the matching transport:

| Transport | Probe | Target |
| --- | --- | --- |
| AMQP | `transport.amqp.connectivity` | Opens the configured shared connection |
| Kafka | `transport.kafka.connectivity` | Describes the cluster within the check timeout |
| AWS SQS | `transport.sqs.connectivity` | Reads queue attributes for the configured target |
| Azure Service Bus | `transport.azure_service_bus.connectivity` | Peeks the configured target with listen permission |

SQS and Azure Service Bus require an explicit entity target so the probe uses narrow data-plane permissions, and the probe reports degraded when no target is configured rather than treating an unopened client as healthy. The in-memory transport has no external dependency and registers no connectivity probe.

## Built-in Probes: Library Checks

Library modules register these probes when the matching feature is enabled:

| Probe | Registering package | Non-healthy meaning |
| --- | --- | --- |
| `litebus.idempotency.store` | `LiteBus.Messaging` | No `IIdempotencyStore` is registered for command idempotency |
| `litebus.audit.trail` | `LiteBus.Auditing` | No `IAuditTrail`, or no `IAuditActorResolver` while auditing |
| `litebus.tenancy.metadata` | `LiteBus.Messaging` | The default tenant metadata provider answers every tenant |
| `litebus.problem-catalog` | `LiteBus.Extensions.AspNetCore` | Reports the refusal catalog, or the shared default catalog |
| `litebus.declarations` | `LiteBus.Messaging` | A report-mode `RequireDeclaration` lists messages with no position |
| `saga.stuck` | `LiteBus.Saga.Extensions.OpenTelemetry` | Held or running saga rows stayed past their configured age |

A degraded `litebus.tenancy.metadata` result means schedules read occurrences in UTC and per-tenant zones and cultures stay unknown until you register an application `ITenantMetadataProvider`. The `litebus.declarations` probe registers through a report-mode `RequireDeclaration` rather than by hand, reports degraded with the undeclared message names grouped by the omitted declaration, and carries the per-message source table under `sources` for healthy and degraded results.

## Built-in Probes: Store Schema and Audit Anchors

Storage adapters register a schema probe per store component, and each probe fails when the table does not match the current schema version:

| Probe | Store area |
| --- | --- |
| `inbox.postgresql.schema` | PostgreSQL inbox table |
| `outbox.postgresql.schema` | PostgreSQL outbox table |
| `idempotency.postgresql.schema` | PostgreSQL command idempotency table |
| `audit.postgresql.schema` | PostgreSQL audit tables |
| `recurring.postgresql.schema` | PostgreSQL recurring leases table |
| `recurring.postgresql.occurrences` | PostgreSQL recurring occurrences table |
| `inbox.sqlite.schema` | SQLite inbox table |
| `outbox.sqlite.schema` | SQLite outbox table |
| `saga.sqlite.schema` | SQLite saga table |
| `commands.idempotency.sqlite.schema` | SQLite idempotency table |
| `auditing.sqlite.schema` | SQLite audit tables |
| `commands.recurring.sqlite.schema` | SQLite recurring leases table |
| `commands.recurring.sqlite.occurrences` | SQLite recurring occurrences table |

Audit anchor adapters register connectivity probes for their checkpoint stores:

| Probe | Registering package |
| --- | --- |
| `auditing.anchor.azure_blob.connectivity` | `LiteBus.Auditing.Anchors.AzureBlob` |
| `auditing.anchor.s3.connectivity` | `LiteBus.Auditing.Anchors.S3` |

Run the storage schema creation step or fix drift when a schema probe fails, before you enable the matching processor. LiteBus does not mutate an incompatible table to match the running release.

## Saga Stuck-Instance Probe

`SagaStuckInstancesDiagnosticCheck` in `LiteBus.Saga.Extensions.OpenTelemetry` reads through `ISagaStore.QueryAsync` and reports rows that stayed `Held` or `Running` longer than the configured age. It returns degraded with scanned counts, stuck counts, oldest ages, and up to ten instance identities per status, healthy when no row exceeds its age, and unhealthy when no `ISagaStore` is registered. Register `SagaStuckInstancesOptions` in the container to change the limits, and register the probe on the host manifest through your hosting adapter.

| Option | Default | Meaning |
| --- | --- | --- |
| `HeldAge` | 1 hour | Longest a held row may wait for its wakeup |
| `RunningAge` | 24 hours | Longest a running row may go without progress |
| `Take` | 100 | Maximum held and running rows each query reads |

The probe reports stuck rows and does not repair or resume them. Check wakeups and retries for the reported correlations, then follow the saga guidance in [Sagas](../durable-messaging/sagas.md).

## Probe Limits

Both the health-check registration and the management endpoints accept the same run limits through `DiagnosticCheckRunOptions`:

| Option | Default |
| --- | --- |
| `FailHealthWhenNoProbes` | `true` |
| `DiagnosticChecks.Timeout` | 5 seconds per probe |
| `DiagnosticChecks.MaxParallelism` | 4 probes |
| `DiagnosticChecks.RunTimeout` | `null`, derived from probe count and timeout |

`Timeout` bounds one probe, and a probe that overruns it reports unhealthy. `RunTimeout` bounds the whole run, and registering the health check or the management endpoints rejects a negative value. When `RunTimeout` is `null`, the runner derives the budget by packing the probe count into `MaxParallelism` lanes at `Timeout` per probe and allows a 1-second grace for in-flight per-probe timeouts to land. When `RunTimeout` is set, the runner cancels probes still running when the budget expires and reports them unhealthy. Probes must observe the cancellation token they receive, because a probe that ignores it keeps running after its outcome is reported.

## Export Traces and Metrics With OpenTelemetry

Register meters and activity sources through the matching `*.Extensions.OpenTelemetry` package for each axis you run. Each package adds one meter and, where the axis emits spans, one activity source to your provider builders:

| Package | Registration calls |
| --- | --- |
| `LiteBus.Messaging.Extensions.OpenTelemetry` | `AddLiteBusMediationInstrumentation()`, `AddLiteBusMediationMetrics()` |
| `LiteBus.Inbox.Extensions.OpenTelemetry` | `AddLiteBusInboxInstrumentation()`, `AddLiteBusInboxMetrics()` |
| `LiteBus.Outbox.Extensions.OpenTelemetry` | `AddLiteBusOutboxInstrumentation()`, `AddLiteBusOutboxMetrics()` |
| `LiteBus.Transport.Extensions.OpenTelemetry` | `AddLiteBusTransportInstrumentation()`, `AddLiteBusTransportMetrics()` |
| `LiteBus.Transport.Amqp.Extensions.OpenTelemetry` | `AddLiteBusAmqpMetrics()` |
| `LiteBus.Auditing.Extensions.OpenTelemetry` | `AddLiteBusAuditingMetrics()` |
| `LiteBus.Saga.Extensions.OpenTelemetry` | `AddLiteBusSagaInstrumentation()`, `AddLiteBusSagaMetrics()` |

```csharp
tracerProviderBuilder
    .AddLiteBusMediationInstrumentation()
    .AddLiteBusInboxInstrumentation()
    .AddLiteBusOutboxInstrumentation()
    .AddLiteBusTransportInstrumentation()
    .AddLiteBusSagaInstrumentation();

meterProviderBuilder
    .AddLiteBusMediationMetrics()
    .AddLiteBusInboxMetrics()
    .AddLiteBusOutboxMetrics()
    .AddLiteBusTransportMetrics()
    .AddLiteBusAmqpMetrics()
    .AddLiteBusAuditingMetrics()
    .AddLiteBusSagaMetrics();
```

Ingress counters use the same `LiteBus.Inbox` meter as inbox processor metrics, so `AddLiteBusInboxMetrics()` exports both. The shared `LiteBus.Transport` meter records transport circuit breaker gauges tagged by `litebus.transport.broker`. By default mediation records one span per message with duration and outcome instruments, while per-stage spans and per-stage durations stay opt-in through `MediationTelemetryOptions.StageSpans` and `MediationTelemetryOptions.StageMetrics` because mediation volume exceeds durable-processing volume by orders of magnitude. Public instrument and activity names are stable consumer contract, so renames or removals are breaking changes. Wire trend alerts to the queue-depth gauges and dead-letter counts described in [Management Endpoints and Message States](management-endpoints.md).

## Fix Common Symptoms

| Symptom | Action |
| --- | --- |
| Health always unhealthy | Register a probe, or confirm which probe reports the failure |
| Schema probe fails | Run schema creation or fix drift for that store |
| Metrics missing | Add the axis OpenTelemetry package and check the exporter |
| SQS or Azure probe degraded | Configure the explicit entity target for the probe |

## Next

- [Management Endpoints and Message States](management-endpoints.md) -- map `GET /litebus/health` and read queue states.
- [Runbook, Troubleshooting, and Performance](runbook-and-troubleshooting.md) -- triage unhealthy probes and stuck processors.
- [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) -- compose `AddLiteBus` and provider registrations.
