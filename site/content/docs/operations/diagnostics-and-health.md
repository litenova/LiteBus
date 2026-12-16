# Diagnostics and Health

LiteBus reports its readiness through framework-neutral diagnostic probes collected on the module manifest. The ASP.NET Core and OpenTelemetry packages bridge those probes to health checks and metrics.

> **This page is for** developers who wire LiteBus readiness probes and metrics into their host.
>
> **After reading it** you can register probes, expose them through health endpoints, and set probe limits. Continue with [Management Endpoints](management-endpoints.md).

```csharp
builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(_ => { });
    liteBus.AddInbox(inbox =>
    {
        inbox.UsePostgreSqlStorage(pg => pg.UseConnectionString(connectionString));
        inbox.AddDiagnosticCheck<OutboxBacklogCheck>("payments.outbox.backlog");
    });
});

builder.Services.AddHealthChecks().AddLiteBus();
```

Each probe implements `IDiagnosticCheck`, which requires `Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken)`. You register probes with `AddDiagnosticCheck<TCheck>(string name)` on `InboxModuleBuilder` and `OutboxModuleBuilder`. `DiagnosticCheckRunner` in `LiteBus.Runtime.Abstractions` executes manifest probes with bounded parallelism, a timeout per probe, exception isolation, and caller cancellation. Both `AddHealthChecks().AddLiteBus()` and `GET /litebus/health` use the same runner.

## Install the Right Packages

| Package | Role |
| :--- | :--- |
| `LiteBus.Runtime.Abstractions` | `IDiagnosticCheck`, `DiagnosticCheckRunner`, and `LiteBusHostManifest` |
| `LiteBus.Extensions.Diagnostics.HealthChecks` | `AddLiteBus()` health check through `DiagnosticCheckRunner` |
| `LiteBus.Inbox.Extensions.OpenTelemetry` | Inbox activity source and meter registration |
| `LiteBus.Outbox.Extensions.OpenTelemetry` | Outbox activity source and meter registration |
| `LiteBus.Auditing.Extensions.OpenTelemetry` | Auditing meter registration |
| `LiteBus.Transport.Extensions.OpenTelemetry` | Shared transport activity source and meter registration |
| `LiteBus.Extensions.AspNetCore` | Management routes and `GET /litebus/health` through `DiagnosticCheckRunner` |

## Register a Probe

Write a probe in application code for schema validation, broker connectivity, or deployment-specific readiness rules. The name you pass to `AddDiagnosticCheck<TCheck>` must equal the probe `Name` property. When the names differ, the probe reports unhealthy. `AddLiteBus` registers each probe implementation as a singleton. You need no separate service registration.

```csharp
public sealed class OutboxBacklogCheck : IDiagnosticCheck
{
    public string Name => "payments.outbox.backlog";

    public Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new DiagnosticResult(DiagnosticStatus.Healthy, "Backlog within bound."));
    }
}
```

```csharp
inbox.AddDiagnosticCheck<OutboxBacklogCheck>("payments.outbox.backlog");
```

When you call `UsePostgreSqlStorage`, the PostgreSQL inbox and outbox storage adapters already register their schema probes (`inbox.postgresql.schema` and `outbox.postgresql.schema`). The SQLite storage adapters register schema probes for inbox (`inbox.sqlite.schema`), outbox (`outbox.sqlite.schema`), saga (`saga.sqlite.schema`), command idempotency (`commands.idempotency.sqlite.schema`), auditing (`auditing.sqlite.schema`), and recurring commands (`commands.recurring.sqlite.schema` and `commands.recurring.sqlite.occurrences`). Do not register those library probes again under another name. One implementation type under two names fails composition. One name shared by two probe types fails it too.

## Read Broker Probes

Root transport modules register these broker probes automatically:

| Transport | Probe | Target and permission |
| :--- | :--- | :--- |
| AMQP | `transport.amqp.connectivity` | Opens the configured shared connection |
| Kafka | `transport.kafka.connectivity` | Describes the cluster within `ConnectivityCheckTimeout` |
| AWS SQS | `transport.sqs.connectivity` | Reads `QueueArn` from `ConnectivityCheckQueueUrl` with `sqs:GetQueueAttributes` |
| Azure Service Bus | `transport.azure_service_bus.connectivity` | Peeks `ConnectivityCheckTarget` with entity listen permission |

SQS and Azure Service Bus require an explicit entity target so the probe can use narrow data-plane permissions. When no target is configured, the registered probe reports degraded instead of treating an unopened client as healthy. In-memory transport has no external dependency. It does not register a connectivity probe.

## Read Library Probes

Library modules register these probes when the matching feature is enabled. A non-healthy result names the registration or configuration to fix before the first message arrives.

| Probe | Registering package | Meaning of a non-healthy result |
| :--- | :--- | :--- |
| `litebus.idempotency.store` | `LiteBus.Messaging` | Idempotency is enabled but no `IIdempotencyStore` is registered, so a repeated command cannot be recognized. Register an idempotency store implementation. |
| `litebus.audit.trail` | `LiteBus.Auditing` | No `IAuditTrail` is registered, the trail is a singleton holding one session, or no `IAuditActorResolver` is registered (degraded). Register the trail and actor resolver the application uses. |
| `litebus.tenancy.metadata` | `LiteBus.Messaging` | Tenancy uses the default metadata provider, so every tenant reads as unknown metadata. Register an application `ITenantMetadataProvider` for per-tenant zones and cultures. |
| `litebus.problem-catalog` | `LiteBus.Extensions.AspNetCore` | Reports the registered refusal problem catalog, or the shared default catalog when none is registered. A healthy result with no catalog means refusals answer from the defaults. |
| `saga.stuck` | `LiteBus.Saga.Extensions.OpenTelemetry` | Saga instances stayed held or running past the configured age. Read the reported instance identities and check wakeups and retries for those correlations. |
| `inbox.sqlite.schema` | `LiteBus.Inbox.Storage.Sqlite` | The SQLite inbox table does not match the current schema version. Run the schema creation step or fix drift before enabling the inbox processor. |
| `outbox.sqlite.schema` | `LiteBus.Outbox.Storage.Sqlite` | The SQLite outbox table does not match the current schema version. Run the schema creation step or fix drift before enabling the outbox processor. |
| `saga.sqlite.schema` | `LiteBus.Saga.Storage.Sqlite` | The SQLite saga table does not match the current schema version. Run the schema creation step or fix drift before using the saga store. |
| `commands.idempotency.sqlite.schema` | `LiteBus.Commands.Storage.Sqlite` | The SQLite idempotency table does not match the current schema version. Run the schema creation step or fix drift before claiming idempotency keys. |
| `auditing.sqlite.schema` | `LiteBus.Auditing.Storage.Sqlite` | The SQLite audit tables do not match the current schema version. Run the schema creation step or fix drift before writing audit records. |
| `commands.recurring.sqlite.schema` | `LiteBus.Commands.Recurring.Storage.Sqlite` | The SQLite recurring leases table does not match the current schema version. Run the schema creation step or fix drift before scheduling recurring commands. |
| `commands.recurring.sqlite.occurrences` | `LiteBus.Commands.Recurring.Storage.Sqlite` | The SQLite recurring occurrences table does not match the current schema version. Run the schema creation step or fix drift before scheduling recurring commands. |

## Read Declaration Sources

A report-mode `RequireDeclaration` registers the `litebus.declarations` probe. One probe lists every report-mode requirement's offenders, so positions are adopted message by message until the probe reports healthy and the requirement changes to fail enforcement.

| Status | Meaning |
| :--- | :--- |
| `Healthy` | Every registered message states a position on every reported declaration. |
| `Degraded` | One or more messages state no position. The description lists them grouped by the omitted declaration and the scope of the requirement it violated. |
| `Unhealthy` | The message catalog, the declaration report, or the composition model is not registered. Register the probe through a report-mode `RequireDeclaration` rather than by hand. |

The result data carries the per-message declaration source table under `sources` on healthy and degraded results:

| Key | Contents |
| :--- | :--- |
| `component` | `declarations` |
| `undeclaredCount` | The number of messages stating no position. A dashboard reads the count without parsing the description. |
| `undeclared` | The undeclared message names, on degraded results only. |
| `sources` | Each registered message with each effective declaration value type it holds and the source that supplied it: `Attribute`, `Definition`, `Default`, `Convention`, `Exemption`, or `Source`. `Source` means a multi-message declaration source stated the value for the message. |

Keys are full type names, because two modules may register messages or declare values under one simple name. Every catalog message appears, including one that declares nothing, so a bare message reads as an empty table rather than as a message the probe never saw. The unhealthy branch carries no source table; it reports which registration is missing instead. [Message Definitions](../concepts/message-definitions.md) explains the six sources and their precedence, and how `ICompositionModel.ToJson()` exports the same table with values, scopes, and rationales for CI diffs and compliance records.

## Set Probe Limits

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

| Option | Location | Default |
| :--- | :--- | :--- |
| `FailHealthWhenNoProbes` | `LiteBusManagementOptions` | `true` |
| `FailHealthWhenNoProbes` | `LiteBusHealthCheckOptions` | `true` |
| `DiagnosticChecks.Timeout` | Management and health-check options | 5 seconds per probe |
| `DiagnosticChecks.MaxParallelism` | Management and health-check options | 4 probes |
| `DiagnosticChecks.RunTimeout` | Management and health-check options | `null`, which derives the budget from probe count, `MaxParallelism`, and `Timeout` |
| Meter names | Public constants on axis telemetry types | Stable consumer contract |

`Timeout` bounds one probe. A probe that overruns it reports unhealthy. `RunTimeout` bounds the whole run. Registering the health check or the management endpoints rejects a negative `RunTimeout`.

When `RunTimeout` is `null`, the runner derives the budget from the worst case. It packs the probe count into `MaxParallelism` lanes at `Timeout` per probe. It then allows a 1-second grace after a computed budget expires, so in-flight per-probe timeouts can land. When `RunTimeout` is set, the runner cancels probes still running when the budget expires. It reports them unhealthy.

When the manifest has zero probes and `FailHealthWhenNoProbes` is true, the endpoint returns a degraded or unhealthy status. Set it to false only in local samples without probes. In production, keep the default true. Register at least one probe. The Generic Host health registration carries `litebus` and `ready` tags so you can filter a readiness endpoint with the standard health-check predicate. [Architecture](../architecture/README.md) lists the telemetry instrument names. Renames are breaking changes.

## Export Metrics

Register meters and activity sources through the matching `*.Extensions.OpenTelemetry` packages. In the example below, each pair of calls registers one package with one meter and one activity source.

```csharp
tracerProviderBuilder
    .AddLiteBusMediationInstrumentation()
    .AddLiteBusInboxInstrumentation()
    .AddLiteBusOutboxInstrumentation()
    .AddLiteBusTransportInstrumentation();

meterProviderBuilder
    .AddLiteBusMediationMetrics()
    .AddLiteBusInboxMetrics()
    .AddLiteBusOutboxMetrics()
    .AddLiteBusTransportMetrics();
```

Ingress counters use the same `LiteBus.Inbox` meter as inbox processor metrics, so `AddLiteBusInboxMetrics()` exports both. The shared `LiteBus.Transport` meter records transport circuit breaker gauges. The `litebus.transport.broker` tag identifies the active adapter.

By default, mediation records one span per message, with duration and outcome instruments. Per-stage spans and per-stage durations are opt-in through `MediationTelemetryOptions.StageSpans` and `MediationTelemetryOptions.StageMetrics`, because mediation volume exceeds durable-processing volume by orders of magnitude.

The [OpenTelemetry Metric Catalog](../architecture/README.md#opentelemetry-metric-catalog) lists every public instrument name with its meter, constant, and description. Public `const` instrument and activity names are consumer contract, so renames or removals are breaking changes. Wire trend alerts to the queue-depth gauges and dead-letter counts. [Message States and Alerting](message-states.md) says what to alert on.

## Health Coverage

| Guaranteed | Not guaranteed |
| :--- | :--- |
| Manifest lists all registered probes at build time | Automatic schema migration |
| Health aggregates probe results when checks are registered | Liveness without probes unless you disable `FailHealthWhenNoProbes` |
| One hanging or failing probe cannot prevent sibling outcomes | A connectivity claim when SQS or Azure has no configured entity target |

The Generic Host bridge supervises LiteBus background loops separately from readiness probes. Unexpected loop faults request application shutdown. The bridge rethrows them to the host. The ingress background service treats a normal consumer exit as recoverable and restarts it after the configured retry interval.

## Fix Common Symptoms

| Symptom | Action |
| :--- | :--- |
| Health always unhealthy | Register at least one probe or set `FailHealthWhenNoProbes` to false |
| Schema probe fails | Run `EnsureAsync` or fix drift; see [PostgreSQL Schema Management](../integrations/postgresql-schema-management.md) for PostgreSQL probes and [SQLite Shared Infrastructure](../catalog/storage/storage.sqlite.shared-infra.md) for SQLite probes |
| Missing metrics | Add the axis OpenTelemetry package and verify your exporter pipeline |

## Details

| Scenario | Location |
| :--- | :--- |
| Probe manifest contents | `LiteBus.Runtime.UnitTests` composition tests |
| Health check integration | `LiteBus.Extensions.IntegrationTests` |
| `FailHealthWhenNoProbes` | `LiteBus.Extensions.IntegrationTests` management tests |
| Broker readiness | `LiteBus.Transport.UnitTests` and durable broker end-to-end suites |

## Next

- [Hosted Services](../architecture/hosted-services.md)
- [Management Endpoints](management-endpoints.md)
