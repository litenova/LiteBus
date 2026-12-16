# Hosted Services

LiteBus modules register startup work, background loops, and diagnostic probes on a host manifest, and the generic host bridge runs them after `AddLiteBus` builds the manifest. This page shows how to register that work and run it with or without the generic host.

> **This page is for** developers who register inbox, outbox, or recurring command modules and run them on the generic host.
>
> **After reading it** you can enable processors, set schema startup behavior, and run the same work without the generic host. Continue with [Diagnostics and Health](../operations/diagnostics-and-health.md).

```csharp
builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(_ => { });
    liteBus.AddCommands(commands => commands.RegisterFromAssembly(typeof(MyCommandHandler).Assembly));

    liteBus.AddInbox(inbox =>
    {
        inbox.Contracts.Register<MyCommand>("my.command", 1);
        inbox.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
        inbox.UseInProcessDispatch();
        inbox.EnableInboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
    });
});
```

You register storage, dispatch, and processor hosting inside one builder lambda. The builder records your choices before module build, so the order of calls inside the lambda does not change the resolved path. Startup tasks run sequentially before any background service loop starts.

## Register Work on the Manifest

Modules register host work through `IModuleConfiguration`. `AddLiteBus` exposes the result as `LiteBusHostManifest`. Use the manifest to see what a composition registered.

| Surface | Responsibility | Package |
| :--- | :--- | :--- |
| `IStartupTask` | One-shot startup work through `RunAsync` | `LiteBus.Runtime.Abstractions` |
| `IModuleConfiguration.RegisterStartupTask` | Manifest entry for startup tasks | `LiteBus.Runtime` |
| `IBackgroundService` | Long-running loop through `ExecuteAsync` | `LiteBus.Runtime.Abstractions` |
| `IModuleConfiguration.RegisterBackgroundService` | Manifest entry for background services | `LiteBus.Runtime` |
| `IDiagnosticCheck` | Framework-neutral readiness probe | `LiteBus.Runtime.Abstractions` |
| `IModuleConfiguration.RegisterDiagnosticCheck` | Manifest entry used by module `Build` methods | `LiteBus.Runtime` |
| `LiteBusHostManifest` | Resolved manifest after module build | `LiteBus.Runtime.Abstractions` |
| Generic host bridge | Maps manifest entries to one `IHostedService` orchestrator | `LiteBus.Runtime.Extensions.Hosting`, `LiteBus.Runtime.Extensions.Microsoft.Hosting`, `LiteBus.Runtime.Extensions.Autofac.Hosting` |
| `ValidateLiteBusHost()` | Resolves manifest entries and hosted services from a built provider without starting it | `LiteBus.Runtime.Extensions.Microsoft.Hosting` |
| `AuditHashSchemeStartupCheck` | Startup task that validates the audit hash scheme for the configured document | `LiteBus.Auditing` |
| `AuditLinkSweepBackgroundService` | Background loop that links pending audit records | `LiteBus.Auditing` |
| `CheckpointPublishBackgroundService` | Background loop that publishes audit checkpoints | `LiteBus.Auditing` |

Compose through parent module builders. Register storage, dispatch, and ingress inside `AddInbox` or `AddOutbox` with `Use*` extensions. Do not register host framework types directly from core or adapter packages.

## Enable the Inbox Processor

```csharp
builder.AddInbox(inbox =>
{
    inbox.Contracts.Register<MyCommand>("my.command", 1);
    inbox.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
    inbox.UseInProcessDispatch();
    inbox.EnableInboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
});
```

`EnableInboxProcessor` registers `InboxProcessorBackgroundService` on the manifest. You must register one storage module and one dispatcher module on the same builder first. When the processor is enabled without a dispatcher, the inbox module throws at build time. `PollInterval` defaults to one second, `StartupDelay` defaults to zero, and `UseAdaptivePolling` defaults to true.

## Enable the Outbox Processor

```csharp
builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);
    outbox.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
    outbox.UseInProcessDispatch();
    outbox.EnableOutboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
});
```

`EnableOutboxProcessor` registers `OutboxProcessorBackgroundService` on the manifest. The same rule applies. Register storage and dispatch on the same builder before you enable the processor.

## Enable Cleanup Services

```csharp
builder.AddInbox(inbox => inbox.EnableCleanup(host => host.Retention = TimeSpan.FromDays(30)));
builder.AddOutbox(outbox => outbox.EnableCleanup(host => host.Retention = TimeSpan.FromDays(30)));
```

`EnableCleanup` on `InboxModuleBuilder` registers `InboxCleanupBackgroundService` on the manifest, and `EnableCleanup` on `OutboxModuleBuilder` registers `OutboxCleanupBackgroundService`. The loop runs only when cleanup is enabled on that builder. `InboxCleanupHostOptions` and `OutboxCleanupHostOptions` expose `Enabled`, `Interval` (default one hour), and `Retention`. When `Retention` is `null`, the loop does not delete rows. Each pass deletes terminal rows older than the retention cutoff.

## Control Service Lifetime

The bridge composes manifest background services and startup tasks as singleton host adapters. Processors open a fresh scope for every leased envelope through `IMessageDispatchScopeFactory`. `MessageMediator` creates one dispatch scope per mediation and resolves every handler from it.

When your handler needs a `DbContext` or another scoped service, register handlers with scoped lifetime. That is the default from `RegisterFromAssembly`. Do not inject scoped services directly into singleton processor services.

Scoped means per mediation, not per request. The dispatch scope is a sibling of the ambient HTTP request scope, so keep three consequences in mind:

- A scoped `DbContext` in your handler is not the request `DbContext`.
- Two `SendAsync` calls inside one HTTP request get different scoped instances, so one unit of work cannot span two commands.
- A test that resolves a scoped service from its own scope does not touch the instance your handler used.

For per-mediation state, take `IExecutionContext` as a constructor dependency and use its `Data` store. It is registered scoped and follows the message rather than the surrounding scope.

## Configure Storage Schema Startup

```csharp
inbox.UsePostgreSqlStorage(postgres =>
{
    postgres.UseDataSource(dataSource);
    postgres.EnsureSchemaCreationOnStartup();
});
```

When schema initialization is enabled, which is the default, `UsePostgreSqlStorage` registers the inbox or outbox schema initializer as `IStartupTask`. `EnsureAsync` creates missing tables and rejects incompatible shapes without converting them. The PostgreSQL inbox schema is version 1. The PostgreSQL outbox and saga schemas are version 2.

Apply DDL in your deploy path. Call `ValidateAsync` in deploy checks. When migrations own all DDL, call `DisableSchemaInitialization()`. See [PostgreSQL Schema Management](../integrations/postgresql-schema-management.md).

The SQLite storage bridges register their schema initializer as an `IStartupTask` in the same way. `EnsureSchemaCreationOnStartup` defaults to enabled on the SQLite inbox and outbox builders, and `DisableSchemaInitialization()` turns it off when migrations own the schema. `UseSqliteDefaults(...)` from `LiteBus.Storage.Sqlite` registers the shared SQLite defaults at the root composition boundary.

## Consume Broker Messages with Ingress

`UseAmqpIngress` registers `TransportInboxIngressConsumer` by default. Call `ingress.DisableIngressConsumer()` or set `ingress.HostOptions.Enabled = false` to register the handler without a consumer loop. Register `AddAmqpTransport(connectionOptions)` once at the root composition boundary. AMQP ingress and dispatch share its `IMessageConsumer` and `ITransportPublisher`. Neither feature adapter creates broker connectivity during `Build()`.

## Send Commands on a Loop

```csharp
registry.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(SendDueRemindersCommand).Assembly)
    .AddRecurring(
        () => new SendDueRemindersCommand { BatchSize = 50 },
        host => host.Interval = TimeSpan.FromMinutes(5)));
```

`CommandModuleBuilder.AddRecurring` from `LiteBus.Commands.Recurring` registers `RecurringCommandBackgroundService<TCommand>` through the manifest, one per registered command type. Each pass opens its own dispatch scope and sends one command. `CommandModuleBuilder.AddRecurringBatch` from the same package registers `RecurringCommandBatchBackgroundService<TSource>` through the manifest, one per registered source type. Each pass resolves the source from a fresh dispatch scope, reads the batch, and sends it as one batch through `ICommandBatchMediator.TrySendManyAsync`. An empty batch sends nothing and waits `Interval`. A committed batch that reports more work through `HasMoreWork` starts the next pass without waiting, and a batch that a refusal rolls back is logged at Warning (EventId 2107) and waits `ErrorBackoff`.

When a pass throws, the loop logs the failure and continues after `ErrorBackoff`, which defaults to five minutes. When `RecurringCommandHostOptions.IsConcurrencyConflict` classifies a pass as a lost race (an optimistic-concurrency conflict, a deadlock, or a serialization failure), the loop logs at Information (EventId 2104) and waits `Interval`, which defaults to one minute. A result that implements `IRecurringWorkReport` with `HasMoreWork` set to true skips the interval so a backlog clears without idle waits.

Unless the command sets `RequireLease`, the loop runs on every host instance. `RequireLease` takes a named lease before each pass and skips the pass when another instance holds it. `LiteBus.Commands.Recurring.Storage.PostgreSql` supplies a PostgreSQL advisory-lock lease. Use inbox or outbox processors for work that must be claimed exactly once per message. See [Recurring Commands](../integrations/recurring-commands.md).

`CommandModuleBuilder.AddRecurringForEachTenant` from the same package registers `RecurringTenantSweepBackgroundService<TCommand>` through the manifest, one per registered command type. Each pass reads its tenants under `RecurringCommandHostOptions.SourceIdentity`, which defaults to `ExecutionIdentity.System`, and sends one command per tenant. A sweep with `TenantSchedule` set waits for the earliest occurrence across its tenants and sends only for the tenants whose occurrence is due; `RequireLease` with `RecurringLeaseScope.Tenant` or `RecurringLeaseScope.TenantOccurrence` single-flights per tenant instead of per pass. Scheduled loops record each occurrence they run through `IRecurringOccurrenceStore`, which `UsePostgreSqlRecurringLease` backs with the `litebus_recurring_occurrences` table. See [Recurring Commands](../integrations/recurring-commands.md).

Set `RecurringCommandHostOptions.Schedule` to align passes to wall-clock occurrences instead of waiting `Interval` between passes. `CronSchedules.FromExpression(...)` in `LiteBus.Commands.Recurring.Schedules.Cron` builds such a schedule from a cron expression, with an optional time zone. `RecurringCommandHostOptions.MissedOccurrencePolicy` selects what happens after a missed occurrence: `Skip` by default, or `FireOnce` to run one catch-up pass for a recent miss. See [Recurring Commands](../integrations/recurring-commands.md).

## Run Without the Generic Host

When you do not use the generic host, resolve `InboxProcessorBackgroundService` or any manifest `IBackgroundService` and call `ExecuteAsync`. Resolve schema initializers or any `IStartupTask` and call `RunAsync` for manual startup work.

## Testing With WebApplicationFactory Hosts

Reference `LiteBus.Testing.Hosting` in test projects that use a generic host. Its `LiteBusHostedServiceExtensions` helpers control the LiteBus hosted services that `AddLiteBus` registers, so a test can drive processing explicitly or wait for it to settle without polling delays.

```csharp
services.DisableLiteBusBackgroundServices();
var outboxHostedService = LiteBusHostedServiceExtensions.GetOutboxProcessorHostedService(provider);
await LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
```

Call `DisableLiteBusBackgroundServices()` on the service collection after `AddLiteBus` and before the provider or host builds, from the factory service configuration callback in a `WebApplicationFactory` test. It removes only the LiteBus hosted service registrations, so hosted services the application registered itself stay registered, and manifest startup tasks and background services never start. Drive outbox passes explicitly with the helpers in [Testing](../testing/README.md#deterministic-durable-messaging-tests) instead.

Call `GetOutboxProcessorHostedService(provider)` to resolve the generic-host adapter that runs the outbox processor loop. It throws `InvalidOperationException` when the outbox processor is not enabled in the composition.

Call `WaitForOutboxIdleAsync(provider, timeout)` when background processors stay enabled. It waits until no immediate dispatch is in flight and no pending, publishing, or failed envelope blocks the outbox, then completes instead of leaving the test to poll with fixed delays. It throws `TimeoutException` when the outbox is still not idle after the timeout elapses.

## Details

| Fact | Value |
| :--- | :--- |
| `IDiagnosticCheck.Name` | Must equal the name passed to `AddDiagnosticCheck<TCheck>(string name)` on the inbox or outbox builder |
| Startup failure | When a startup task throws, host startup fails closed. Background services do not start, and the exception propagates from `IHostedService.StartAsync` |
| Loop failure | When a LiteBus loop throws unexpectedly, the orchestrator requests `IHostApplicationLifetime.StopApplication()` and rethrows for the host to observe |
| Management and health defaults | `FailHealthWhenNoProbes` defaults to true. Probe timeout defaults to five seconds. `MaxParallelism` defaults to four. See [Diagnostics and Health](../operations/diagnostics-and-health.md) |
| Operator queries | `IInboxManager` and `IOutboxManager` expose `GetStatusCountsAsync`, filtered queries, selective requeue, purge guards, and dead-letter replay. See [Operations and Management](../operations/management-endpoints.md) |
| Delayed visibility | Schedule inbox accept or outbox enqueue through `MessageVisibility` on `InboxAcceptMetadata` and `OutboxEnqueueMetadata`, not through separate scheduler interfaces |
| Telemetry names | Instrument names on public telemetry types are part of the stable contract. See [Architecture](README.md) |

## Next

- [Diagnostics and Health](../operations/diagnostics-and-health.md)
- [Operations and Management](../operations/management-endpoints.md)
- [PostgreSQL Schema Management](../integrations/postgresql-schema-management.md)
