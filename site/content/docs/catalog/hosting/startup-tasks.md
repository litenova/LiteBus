# One-Shot Startup Tasks

## Header

- **ID**: `hosting.startup-tasks`
- **Name**: One-shot startup tasks
- **Maturity**: GA
- **Summary**: The manifest contract for startup work that must complete before any background loop starts.

## What It Does

`IStartupTask` defines one method, `RunAsync(CancellationToken)`. Modules register startup task types during composition. The host orchestrator runs each task in order during `StartAsync`, then starts background loops only if all startup tasks succeed.

Common uses include ensuring and validating the schema for inbox, outbox, saga, idempotency, recurring-lease, recurring-occurrence, and audit storage.

## Public Surface

### Consumer Contracts

- `IStartupTask.RunAsync(CancellationToken)`
- `IModuleConfiguration.RegisterStartupTask(Type)`
- `IModuleConfiguration.StartupTasks`

### Registration

- Startup tasks are manifest registrations, not direct `IHostedService` registrations.
- Shipped PostgreSQL tasks: `PostgreSqlInboxSchemaInitializer`, `PostgreSqlOutboxSchemaInitializer`, `PostgreSqlSagaSchemaInitializer`, `PostgreSqlIdempotencySchemaInitializer`, `PostgreSqlRecurringLeaseSchemaInitializer`, `PostgreSqlRecurringOccurrenceSchemaInitializer`, and `PostgreSqlAuditSchemaInitializer`.
- Shipped SQLite tasks: `SqliteInboxSchemaInitializer`, `SqliteOutboxSchemaInitializer`, `SqliteSagaSchemaInitializer`, `SqliteIdempotencySchemaInitializer`, `SqliteRecurringLeaseSchemaInitializer`, `SqliteRecurringOccurrenceSchemaInitializer`, and `SqliteAuditSchemaInitializer`.
- Shipped EF Core tasks: `EfCoreInboxDbContextStartupCheck<TContext>` and `EfCoreOutboxDbContextStartupCheck<TContext>`.
- Other shipped tasks: `TransportObservableMetricsInitializer`, `InProcessOutboxMissingHandlerWarningStartupTask`, and the internal `InboxObservableMetricsInitializer`, `OutboxObservableMetricsInitializer`, and `AuditHashSchemeStartupCheck`.

## Packages

- `LiteBus.Runtime.Abstractions`
- `LiteBus.Runtime`
- Feature packages that contribute startup tasks (for example PostgreSQL storage modules)

## Requires

- `hosting.generic-host-orchestrator`

## Invariants

- Startup tasks execute sequentially in registration order.
- Startup failure prevents background loops from starting.
- Duplicate startup task types are removed, keeping the first registration.
- A type implementing `IBackgroundService` cannot be registered as a startup task, and a type implementing `IStartupTask` cannot be registered as a background service. Both attempts throw `ArgumentException`.

## Non-Goals

- Long-running loops.
- Generic retry policy for startup failures.

## Observability

- Failures propagate to host startup, which fails closed.
- The hosting core emits no dedicated startup-task meter.

## Test Coverage

### Covered Use Cases

#### `ModuleConfigurationTests.RegisterStartupTask_ShouldPreserveFirstRegistrationOrderAndDeduplicate`

- **Use case**: duplicate startup task registration deduplication
- **Test kind**: Unit
- **Description**: registers the same startup type twice
- **Behavior**: inspects the startup task manifest list
- **Expected outcome**: one entry in first registration order
- **Remarks**: `tests/LiteBus.Runtime.UnitTests/ModuleConfigurationTests.cs`

#### `MicrosoftBackgroundServiceHostingExtensionsTests.RegisterBackgroundServices_WhenStartupTaskThrows_ShouldNotStartBackgroundServices`

- **Use case**: startup failure blocks loop startup
- **Test kind**: Unit
- **Description**: one failing startup task and one background service
- **Behavior**: starts the hosted service
- **Expected outcome**: startup exception is raised and background loop does not start
- **Remarks**: `tests/LiteBus.Runtime.UnitTests/MicrosoftBackgroundServiceHostingExtensionsTests.cs`

#### `MicrosoftBackgroundServiceHostingExtensionsTests.RegisterBackgroundServices_WhenStartupTaskRegisteredFirst_ShouldCompleteStartupBeforeContinuousLoop`

- **Use case**: startup-before-loop ordering
- **Test kind**: Unit
- **Description**: a recording startup task sets the completion flag
- **Behavior**: starts the hosted service and observes loop state
- **Expected outcome**: loop starts only after startup flag is set
- **Remarks**: `tests/LiteBus.Runtime.UnitTests/MicrosoftBackgroundServiceHostingExtensionsTests.cs`

### Untested Use Cases

| Gap | Priority | Notes |
| --- | --- | --- |
| Full Generic Host startup with multiple startup tasks across several modules | Medium | Current tests focus on bridge and orchestrator behavior. |
| Automatic retry policy for failed startup tasks | Low | Hosting core does not implement it. |

### Out-of-Scope Use Cases

- Continuous processing loops (`IBackgroundService`).
- Application DDL migration policy beyond startup task hooks.

## References

- [Hosted services](../../architecture/hosted-services.md)
- [PostgreSQL schema management](../../integrations/postgresql-schema-management.md)
