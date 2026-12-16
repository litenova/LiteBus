# Saga

LiteBus saga support keeps correlated state across durable message dispatches, so a multi-step workflow can track progress while the inbox or outbox delivers each message at least once. This page shows how to register sagas, correlate messages, write handlers, complete a workflow, and schedule a later pass.

**Production tier: Extension**

> **This page is for** developers who track a multi-step workflow across durable messages.
>
> **After reading it** you can register saga state, correlate messages by business key, write handlers with `ISagaContext`, complete a workflow atomically, and predict failure behavior. For the durable overview, start with [Reliable Messaging](README.md).

Saga is not a general workflow engine. It keeps one durable state row per workflow instance and gives you a step orchestrator, scheduled wakeups through the outbox, and an OpenTelemetry surface. Branching, parallel steps, and compensation remain application code.

## What a Saga Does

- `SagaProcessorHook` loads saga state before dispatch and saves or completes it after successful dispatch.
- Handlers read and mutate state through injected `ISagaContext` (`GetState`, `SetState`, `Complete`, `SetStatus`).
- State is keyed by `SagaCorrelation` (`CorrelationId`, `SagaDefinitionId`, optional `TenantId`).
- Each row carries a `SagaStatus`, an optional `StatusReason`, and an optimistic lock version.
- Five stores ship: in-memory, SQLite, PostgreSQL, Entity Framework Core, and Marten.
- An optional step orchestrator runs participant commands in dependency order and wakes itself through the outbox scheduler.
- Per-dispatch scope on the singleton `SagaExecutionContext` isolates parallel dispatches that share one correlation. A store version check fences writers across processes.

### Status Values

| Status | Meaning |
| --- | --- |
| `Running` | The workflow is progressing. This is the default for a new row. |
| `Waiting` | The application declared a pause until an external message arrives. Only `SetStatus` writes it. |
| `Held` | The workflow waits for a retry delay or operator attention. The orchestrator writes it with the step reason. |
| `Completed` | The workflow is terminal. `SagaInstance.IsCompleted` is computed from this value. |
| `Faulted` | The workflow ended with a failure. The orchestrator skips a faulted row. |

`IsCompleted` is no longer a stored column. PostgreSQL and SQLite schema version 2 stores `status` and `status_reason`; the upgrade from version 1 backfills `status = 3` for rows whose `is_completed` flag was set and then drops the column.

## Correlation

A saga row is identified by the saga definition identifier, the correlation identifier, and the optional tenant identifier. LiteBus resolves the correlation in one of two ways.

### Business-Key Correlation

Register the messages whose payload carries the workflow key. A starter may create the instance; a continuer only advances one that exists.

```csharp
inbox.EnableSaga(saga =>
{
    saga.DefineState<OrderSagaState>("order-workflow");
    saga.MapContract("orders.saga.advance", "order-workflow");
    saga.MapContract("orders.saga.complete", "order-workflow");

    // The first message for an order creates the row.
    saga.StartsWith<AdvanceOrderSagaCommand>("order-workflow", command => command.OrderId);

    // A later message with no row is skipped instead of creating one.
    saga.ContinuesWith<CompleteOrderSagaCommand>("order-workflow", command => command.OrderId);

    saga.UsePostgreSqlStorage(pg => pg.UseConnectionString(connectionString));
});
```

A starter creates the row when no row exists for the business key and continues an existing row otherwise, so two envelopes with different trace correlation identifiers converge on one saga row. A continuer with no row is skipped and logged at debug level. A selector that returns a blank key leaves the saga scope inactive for that dispatch, and a selector that throws surfaces to the processor retry policy rather than silently splitting the workflow across two rows.

`StartsWith` and `ContinuesWith` register one definition per message type. A conflicting repeat fails composition with `DurableStorageConfigurationException`.

### Envelope Correlation

A contract with no business-key registration keeps the envelope correlation behavior. The hook reads `IProcessorEnvelope.CorrelationId`, which comes from `MessageTrace.Correlated`, `MessageTrace.Workflow`, or `MessageTrace.Distributed` on the accepted or enqueued item.

```csharp
await inbox.AcceptAsync(
    InboxAcceptItem<AdvanceOrderSagaCommand>.From(
        new AdvanceOrderSagaCommand(orderId),
        InboxAcceptMetadata.Immediate with
        {
            Trace = new MessageTrace.Correlated(correlationId),
            Tenant = new TenantScope.Isolated(tenantId)
        }),
    cancellationToken).ConfigureAwait(false);
```

A message without a correlation and without a business-key registration dispatches normally but skips saga scope, so `ISagaContext.IsActive` is false. The tenant identifier participates in the storage key. Omitted tenant predicates on `SagaQueryFilter` and `SagaPurgeFilter` include every tenant; an explicit whitespace predicate selects unscoped rows.

LiteBus never generates a correlation identifier. The application supplies it, or business-key correlation derives it from the message body.

## Packages to Install

| Package | Role |
| --- | --- |
| `LiteBus.Saga` | Core store contract implementation for tests, processor hook, execution context, state registry, step orchestration |
| `LiteBus.Saga.Abstractions` | `ISagaStore`, `ISagaContext`, `ISagaScheduler`, orchestration contracts, filters, exceptions |
| `LiteBus.Saga.InboxIntegration` | `EnableSaga()` on `InboxModuleBuilder` and the command scope re-attach pre-handler |
| `LiteBus.Saga.OutboxIntegration` | `EnableSaga()` on `OutboxModuleBuilder`, the wakeup scheduler, and the outbox event scope pre-handler |
| `LiteBus.Saga.Storage.Sqlite` | SQLite `ISagaStore` with schema bootstrap and upgrade |
| `LiteBus.Saga.Storage.PostgreSql` | PostgreSQL `ISagaStore` with schema bootstrap and upgrade |
| `LiteBus.Saga.Storage.EntityFrameworkCore` | `EfCoreSagaStore<TContext>` for an application-owned `DbContext` |
| `LiteBus.Saga.Storage.Marten` | Marten document store for applications that already use Marten |
| `LiteBus.Saga.Extensions.OpenTelemetry` | Pipeline subscription to the saga source and meter, and the stuck-instance diagnostic probe |
| `LiteBus.Testing.DurableMessaging` | `SagaOrchestratorTestHost<TState, TTrigger>` for deterministic orchestrator tests |

Reference inbox or outbox, command module, and storage packages as needed. See [Dependency Graph](../architecture/dependency-graph.md) for role rules.

## Registration

Saga registers as a child module of one durable axis. Register it through `EnableSaga` on the inbox or the outbox builder, never both, because the saga module registers single bindings that a second registration would conflict with.

```csharp
builder.AddMessaging(_ => { });
builder.AddCommands(commands => commands.RegisterFromAssembly(typeof(AdvanceOrderSagaCommand).Assembly));
builder.AddInbox(inbox =>
{
    inbox.Contracts.Register<AdvanceOrderSagaCommand>("orders.saga.advance", 1);
    inbox.Contracts.Register<CompleteOrderSagaCommand>("orders.saga.complete", 1);
    inbox.UseInMemoryStorage();
    inbox.UseInProcessDispatch();
    inbox.EnableInboxProcessor();

    inbox.EnableSaga(saga =>
    {
        saga.DefineState<OrderSagaState>("order-workflow");
        saga.MapContract("orders.saga.advance", "order-workflow");
        saga.MapContract("orders.saga.complete", "order-workflow");
        saga.StartsWith<AdvanceOrderSagaCommand>("order-workflow", command => command.OrderId);
        saga.ContinuesWith<CompleteOrderSagaCommand>("order-workflow", command => command.OrderId);
        saga.UseInMemoryStorage();
    });
});
```

The callback must select exactly one store. Use `UseInMemoryStorage()`, `UseSqliteStorage(...)`, `UsePostgreSqlStorage(...)`, `UseEntityFrameworkCoreStorage<TContext>(...)`, `UseMarten(...)`, or `RegisterStorage(...)` for a custom `ISagaStorageModule`.

`DefineState<TState>(id)` registers one state type under one stable definition identifier. `RegisterState<TState>(id)` is an alias. `MapContract(contractName, id)` links another message contract to that definition. `MapState<TState>(contractName)` registers the definition and the mapping with one identifier for single-contract workflows.

Module build fails when a mapped definition or a business-key registration has no registered state type, so a misspelled identifier cannot leave the saga silently inactive. Module build also fails when an orchestrator exists without `ISagaScheduler`, or when business-key correlation exists without `IContractReader`.

### Inbox or Outbox

| Entry point | Adds | Use when |
| --- | --- | --- |
| `inbox.EnableSaga(...)` | Saga module and the command scope re-attach pre-handler | Handlers run as inbox commands |
| `outbox.EnableSaga(...)` | Saga module, the outbox event scope pre-handler, and `ISagaScheduler` | Handlers run as outbox events, or an orchestrator schedules wakeups |

The processor hook itself serves both processors. The command scope pre-handler is specific to in-process command mediation, and the event scope pre-handler plus scheduler are specific to outbox dispatch. A composition that needs both nested command dispatch and scheduled wakeups cannot register both entry points; use the outbox entry point and route the inbox messages through a handler that does not depend on the nested command scope, or keep the inbox entry point and schedule wakeups from application code.

## Handler Pattern

Inject `ISagaContext` and mutate state during dispatch:

```csharp
public sealed class AdvanceOrderSagaCommandHandler : ICommandHandler<AdvanceOrderSagaCommand>
{
    private readonly ISagaContext _sagaContext;

    public AdvanceOrderSagaCommandHandler(ISagaContext sagaContext)
    {
        _sagaContext = sagaContext;
    }

    public Task HandleAsync(AdvanceOrderSagaCommand command, CancellationToken cancellationToken = default)
    {
        if (!_sagaContext.IsActive)
        {
            return Task.CompletedTask;
        }

        var state = _sagaContext.GetState<OrderSagaState>();
        state.Step++;
        _sagaContext.SetState(state);
        return Task.CompletedTask;
    }
}
```

Saga handlers are standard `ICommandHandler<TCommand>` or `IEventHandler<TEvent>` implementations registered through the matching module.

Reading state never marks the scope changed, so reading and then calling `Complete()` completes the saga. In-place mutations of the returned instance are detected by comparing its serialized form with the load snapshot, so they persist without `SetState()`. A dispatch that only reads state saves nothing.

When no scope is active, `GetState`, `SetState`, `Complete`, and `SetStatus` throw `InvalidOperationException`.

### Completing a Workflow

```csharp
var state = _sagaContext.GetState<OrderSagaState>();
state.Captured = true;
_sagaContext.SetState(state);
_sagaContext.Complete();
```

A state change combined with `Complete()` in one dispatch is written atomically through `ISagaStore.SaveAndCompleteAsync`, so the final state and the completed status land in one optimistic-concurrency write. You do not need to split the final state change and the completion across two messages. Both completion paths store a null reason: a completed saga keeps no hold reason.

When `Complete()` is the first saga interaction for a correlation, the hook saves the initial state snapshot first and then completes the new row, so the saga is created already completed instead of reporting a concurrency conflict.

### Declaring a Status

`SetStatus(SagaStatus status, string? reason = null)` records the lifecycle state the next store write persists. A status change is persisted together with a state change. It is not persisted when the dispatch only reads state, and a completion-only write stores `Completed` with a cleared reason rather than a status set in that dispatch.

```csharp
_sagaContext.SetStatus(SagaStatus.Waiting, "awaiting-payment");
```

## Failure Semantics and Concurrency

| Scenario | Behavior |
| --- | --- |
| Handler throws | Dispatch fails without saving saga state for that attempt |
| Handler succeeds, `SetState` called, no completion | State persisted with optimistic concurrency (`SagaConcurrencyException` on conflict) |
| Handler succeeds and calls `Complete()` | Dirty state and completion persist in one `SaveAndCompleteAsync` write |
| `Complete()` without a state change | Completion-only path reloads and retries against the current version up to 3 attempts, treating an already completed saga as success |
| `Complete()` with no prior save | Hook saves the initial state snapshot, then completes the new row |
| Dirty-state `SagaConcurrencyException` | Propagates without reloading or replacing concurrent state, leaving the message to inbox or outbox failure policy |
| At-least-once redelivery | The store records only the last applied message ID. A retry of that message skips dispatch. An older message redelivered after a newer one advanced the row runs its handler again. Handlers with external side effects must add their own idempotency. See [Idempotency](../concepts/idempotency.md) |
| Completed saga | Further messages dispatch with an inactive saga scope (`IsActive` is false) and no saga mutation |
| Faulted saga | The processor hook still opens a scope. The orchestrator skips the row |

`SagaExecutionContext` registers as a singleton. Each active scope is keyed by durable message ID, and an instance `AsyncLocal` attaches that scope to the current dispatch flow.

`SagaProcessorHook.PrepareDispatchScope` runs synchronously after `BeforeDispatchAsync` so the dispatcher inherits the attached scope. Before in-process command handlers, `SagaInboxCommandScopePreHandler` attaches the same message-keyed scope. Before outbox event handlers, `SagaOutboxEventScopePreHandler` does the same from the outbox dispatch context.

The hook serializes active dispatches for the same tenant, definition, and correlation inside one process. Store optimistic concurrency remains the cross-process fence. Failed dispatches call `AbandonDispatchScope` and remove their entries from the singleton context.

Correlation serialization is not message ordering. Inbox acquisition is FIFO-like by `created_at`. Equal timestamps, retries, and multiple workers prevent a strict FIFO guarantee.

## Step Orchestrator

`AddOrchestrator<TOrchestrator, TState, TTrigger>()` registers a single-row workflow that sends participant commands in dependency order, checkpoints every completed step, and holds itself with a scheduled wakeup when a step cannot finish.

```csharp
saga.AddOrchestrator<WorkspaceErasureOrchestrator, ErasureState, ErasureTrigger>();
```

The orchestrator implements `ISagaOrchestrator<TState, TTrigger>`, returns `SagaStep<TState>` records with an `After` list, and reports `StepOutcome.Completed`, `StepOutcome.Held(reason, retryAfter)`, `StepOutcome.Failed(error, retryAfter)`, or `StepOutcome.Faulted(error, reason)`. State is persisted as `SagaOrchestration<TState>` under the orchestrator's saga definition identifier, and the trigger registers a business-key starter so its business key converges on one row.

An orchestrator requires a saga store, `ISagaScheduler` from the outbox integration, and `ICommandMediator` from the command module. A composition that misses one fails with a message naming the missing port. `AddOrchestrator` also registers one framework-owned trigger handler per orchestrator and one shared wakeup handler that routes a delivered `SagaOrchestratorWakeup` to the runner owning its saga definition id, so a trigger delivered by the outbox or published through the event mediator reaches `RunTriggerAsync` and a delivered wakeup reaches `ResumeAsync` with no application handler. A wakeup for an unknown definition is ignored. See [Saga Step Orchestrator](../catalog/saga/orchestrator.md) for the pass semantics, step ordering rules, wakeup behavior, and test host.

## Scheduled Wakeups

`ISagaScheduler` schedules a message through the outbox and cancels it by schedule key:

```csharp
await scheduler.ScheduleAfterAsync(
    new OrderTimeout(orderId),
    TimeSpan.FromHours(24),
    $"order-timeout:{orderId}",
    cancellationToken).ConfigureAwait(false);

await scheduler.CancelScheduledAsync($"order-timeout:{orderId}", cancellationToken).ConfigureAwait(false);
```

A scheduled wakeup is an ordinary outbox event. Outbox visibility defers delivery, and the schedule key is stamped on the envelope. Scheduling the same key again removes its pending rows before enqueueing the replacement, and cancelling a key removes its pending rows, so a superseded or cancelled key never delivers. A leased row cannot be removed, so a wakeup leased just before a cancel can still deliver once; the delivery hook suppresses it when its saga is already completed.

The scheduler needs an outbox storage adapter that registers `IOutboxMessageQuery` and `IOutboxPurgeStore`. The in-memory, SQLite, PostgreSQL, and EF Core outbox stores do.

## Durability Model

Saga persistence is a separate write from durable terminal state:

1. During dispatch, the handler runs.
2. On success, `SagaProcessorHook.AfterDispatchAsync` saves saga state, completes it, or writes both through `SaveAndCompleteAsync`.
3. After hooks succeed, inbox or outbox terminal persistence runs.

The hook's saga write and the terminal write are separate steps by default. A process crash between them leaves the saga advanced and the message retryable, so design handlers for at-least-once delivery.

Store packages expose a scoped transactional store for application code that runs inside an ambient transaction provider:

| Store | Selection | Type |
| --- | --- | --- |
| SQLite | `EnableAmbientTransactionProvider()` on the SQLite saga builder | `SqliteTransactionalSagaStore` |
| PostgreSQL | `EnableAmbientTransactionProvider()` on the PostgreSQL saga builder | `PostgreSqlTransactionalSagaStore` |
| Entity Framework Core | Construct `EfCoreSagaStore<TContext>` with the scoped `TContext` | `EfCoreSagaStore<TContext>` |

Each transactional store implements `ISagaStore`. The singleton store the processor hook resolves is unchanged, so a single transaction that spans the hook's saga write and the terminal write still needs application coordination. The transactional store is the seam for application code that already opened a unit of work. See [Saga Store Contract](../catalog/saga/store.md).

## Evolving State Shape

Saga state JSON carries no schema version. Renaming the state class or a property is silent. Unknown members are ignored. Missing members take defaults. An older row can therefore deserialize into a state object that looks valid and has lost fields.

Changing a property type breaks deserialization with a typed `MessageSerializationException` instead. Keep a `Version` property inside the state class that the handler checks and upgrades:

```csharp
public sealed class OrderSagaState
{
    public int Version { get; set; } = 2;
    public int Step { get; set; }
}
```

```csharp
var state = _sagaContext.GetState<OrderSagaState>();

if (state.Version < 2)
{
    // Rows written before Version existed deserialize with Version 0; map retired fields here.
    state.Version = 2;
    _sagaContext.SetState(state);
}
```

For an orchestrated workflow, `TState` is wrapped in `SagaOrchestration<TState>`. Keep migration logic inside `TState` so the wrapper's `State` and `Steps` shape stays untouched.

## Store API

| Type or member | Role |
| --- | --- |
| `ISagaStore.LoadAsync<TState>(...)` | Load by correlation; `null` when no row exists |
| `ISagaStore.SaveAsync<TState>(...)` | Optimistic write with `ExpectedVersion`, `Status`, and `StatusReason` |
| `ISagaStore.SaveAndCompleteAsync<TState>(...)` | Final state and completion in one optimistic write |
| `ISagaStore.CompleteAsync(...)` | Optimistic completion mark that clears the stored reason |
| `ISagaStore.QueryAsync(...)` | Operational summaries filtered by definition, correlation, tenant, completion, or status |
| `ISagaStore.PurgeAsync(...)` | Retention cleanup, oldest first when `Take` is set |
| `SagaSaveItem<TState>`, `SagaCompleteItem` | Store command value objects |
| `SagaInstance<TState>`, `SagaInstanceSummary` | Loaded row and lightweight query result |

`SagaInstance<TState>` carries `Correlation`, `State`, `Version`, `Status`, `StatusReason`, `IsCompleted`, and `LastAppliedMessageId`. `SagaInstanceSummary` carries the same identity and status fields plus `CreatedAt` and `UpdatedAt`.

`SagaQueryFilter` takes optional `SagaDefinitionId`, `CorrelationId`, `TenantId`, `IsCompleted`, and `Status` predicates plus `Take` (default `100`). `SagaPurgeFilter` adds `CompletedBefore` and an optional `Take`. A purge with no predicate and no `Take` throws `ArgumentException`; a zero or negative `Take` throws `ArgumentOutOfRangeException`.

A save or completion with a stale version throws `SagaConcurrencyException`, which carries the conflicting `Correlation`.

Custom stores implement `ISagaStore` and expose an `ISagaStorageModule` selected through `SagaModuleBuilder.RegisterStorage`. See [Saga Store Contract](../catalog/saga/store.md).

## Storage Options

| Store | Package | Persistence | Schema |
| --- | --- | --- | --- |
| In-memory | `LiteBus.Saga` | Process memory | None |
| SQLite | `LiteBus.Saga.Storage.Sqlite` | One SQLite database | Version 2, created or upgraded on startup |
| PostgreSQL | `LiteBus.Saga.Storage.PostgreSql` | One PostgreSQL database | Version 2, created or upgraded on startup |
| EF Core | `LiteBus.Saga.Storage.EntityFrameworkCore` | Application `DbContext` | Application-owned migration |
| Marten | `LiteBus.Saga.Storage.Marten` | Application Marten document store | Marten auto-create or pinned schema |

### SQLite

```csharp
saga.UseSqliteStorage(sqlite =>
{
    sqlite.UseConnectionString("Data Source=app.db");
    sqlite.UseOptions(new SqliteSagaStoreOptions { TableName = "saga_instances" });
});
```

The default table is `litebus_sagas`. `EnsureSchemaCreationOnStartup` defaults to `true`; `ValidateSchemaCreationOnStartup` defaults to `false`. The builder also exposes `UseConnectionFactory`, `UseConnection`, `UseConnectionOptions`, `EnsureSchemaCreationOnStartup()`, `DisableSchemaInitialization()`, and `EnableAmbientTransactionProvider()`. The schema diagnostic check name is `saga.sqlite.schema`. See [SQLite Saga Storage](../catalog/saga/sqlite-storage.md).

### PostgreSQL

```csharp
saga.UsePostgreSqlStorage(pg =>
{
    pg.UseDataSource(dataSource);
    pg.UseOptions(new PostgreSqlSagaStoreOptions
    {
        EnsureSchemaCreationOnStartup = false,
        ValidateSchemaCreationOnStartup = true
    });
});
```

| Option | Default | Role |
| --- | --- | --- |
| `SchemaName` | `public` | Schema that contains the saga table |
| `TableName` | `litebus_saga_instances` | Saga instances table name |
| `EnsureSchemaCreationOnStartup` | `true` | Create or upgrade the schema during host startup |
| `ValidateSchemaCreationOnStartup` | `false` | Validate the schema during host startup |

Startup validation is opt-in on saga, unlike the inbox and outbox PostgreSQL stores. The builder exposes `UseDataSource`, `UseConnectionString`, `UseOptions`, `DisableSchemaInitialization`, and `EnableAmbientTransactionProvider`. There is no `EnsureSchemaCreationOnStartup()` builder method, so migration-owned deployments set the flag through `UseOptions`.

Apply the canonical create script from `PostgreSqlSagaSchema` in the migration, or call `PostgreSqlSagaSchema.ValidateAsync` from deploy checks. `EnsureAsync` upgrades a version 1 table to version 2 and preserves rows. See [PostgreSQL Saga Storage](../catalog/saga/postgresql-storage.md).

### Entity Framework Core

```csharp
saga.UseEntityFrameworkCoreStorage<AppDbContext>(options =>
{
    options.SchemaName = "app";
    options.TableName = "saga_states";
});
```

The context implements `ISagaDbContext` and maps `SagaStateEntity` with `modelBuilder.AddLiteBusSagaModel(...)`. The store resolves `IDbContextFactory<TContext>` and creates one context per operation. An `EfCoreSagaStore<TContext>` constructed with a scoped context joins that context's open transaction. Default table is `litebus_saga_states`. See [EF Core Saga Storage](../catalog/saga/entity-framework-core-storage.md).

### Marten

```csharp
saga.UseMarten();
```

The application registers Marten itself with `AddMarten`; LiteBus resolves `IDocumentStore`. Each saga instance is one `MartenSagaDocument` whose identity is the escaped composite of tenant, saga definition, and correlation, with Marten optimistic concurrency mapped to `SagaConcurrencyException`. `MartenSagaStoreOptions` carries no settings yet. See [Marten Saga Storage](../catalog/saga/marten-storage.md).

Inbox or outbox processor options (`BatchSize`, `LeaseDuration`, and similar) apply unchanged. See [Inbox](inbox.md) and [Outbox](outbox.md).

## Telemetry

`LiteBus.Saga` publishes the activity source and meter name `LiteBus.Saga` on `LiteBusSagaTelemetry` and records five counters with saga and step spans: the processor hook records started once per new instance and completed on both completion paths inside the dispatch span, and the orchestrator runner records started once per new orchestration, step completed per completed step, faulted per failed step attempt, held once per held pass, and completed once per completed pass. `LiteBus.Saga.Extensions.OpenTelemetry` subscribes the pipeline to that source and meter and adds the `saga.stuck` diagnostic probe:

```csharp
tracerProviderBuilder.AddLiteBusSagaInstrumentation();
meterProviderBuilder.AddLiteBusSagaMetrics();
```

| Instrument | Recorded when |
| --- | --- |
| `litebus.saga.started` | The hook or the runner creates a saga instance |
| `litebus.saga.step.completed` | The runner checkpoints a completed orchestration step |
| `litebus.saga.held` | The runner holds a pass with the first open step reason |
| `litebus.saga.completed` | The hook or the runner completes a saga instance |
| `litebus.saga.faulted` | The runner records a failed step attempt |

Spans carry the `litebus.saga.definition`, `litebus.saga.correlation`, and `litebus.saga.step` tags.

`SagaStuckInstancesDiagnosticCheck` (`saga.stuck`) queries the store for `Held` and `Running` rows older than the configured age. `HeldAge` defaults to one hour, `RunningAge` to 24 hours, and `Take` to 100 rows per status. It returns `Degraded` when any row exceeds its age, and `Unhealthy` when no `ISagaStore` is registered. Register it as a diagnostic probe on the host manifest. See [Saga OpenTelemetry](../catalog/saga/opentelemetry.md).

## Limits

| Area | Current Behavior |
| --- | --- |
| Trigger | Inbox command dispatch and outbox event dispatch |
| Storage | Exactly one explicit selection: InMemory, SQLite, PostgreSQL, EF Core, Marten, or a custom `ISagaStorageModule` |
| Handler API | `ISagaContext` injection only |
| Orchestration | `ISagaOrchestrator` runs one row of ordered steps. No branching, parallel steps, or compensation language |
| Scheduler | `ISagaScheduler` through the outbox. No cron host or timer independent of the outbox processor |
| Inbox terminal plus saga persist | Separate writes by default. Transactional stores are available for application-coordinated units of work |
| Duplicate suppression | Only the latest applied message ID. An older redelivery runs its handler again |
| Correlation identifier | Application-supplied, or derived from a business key. Never generated |
| Telemetry | `LiteBus.Saga` emits started, step completed, held, completed, and faulted counters with saga and step spans; the extension subscribes the pipeline and adds the stuck probe |

## Operations

Use `ISagaStore.QueryAsync` and `PurgeAsync` for retention jobs. Scope a purge with a predicate or bound it with `SagaPurgeFilter.Take`. It deletes the oldest matches first. A purge with no predicates and no limit is rejected.

```csharp
var removed = await sagaStore.PurgeAsync(
    new SagaPurgeFilter
    {
        IsCompleted = true,
        CompletedBefore = DateTimeOffset.UtcNow - TimeSpan.FromDays(90),
        Take = 1000
    },
    cancellationToken).ConfigureAwait(false);
```

Monitor `Held` rows and rows that stopped updating with the `saga.stuck` probe. For dirty-state optimistic concurrency failures, retry the durable message or reconcile state manually. Completion-only conflicts retry inside the hook up to 3 attempts.

## Tests

| Test | Proves |
| --- | --- |
| `tests/LiteBus.Storage.UnitTests/Saga/SagaProcessorHookTests.cs` | Load, save, completion, dedup marker, concurrency, and status behavior around dispatch |
| `tests/LiteBus.Storage.UnitTests/Saga/SagaBusinessKeyCorrelationTests.cs` | Starter and continuer business-key resolution, tenant isolation, and cross-trace convergence |
| `tests/LiteBus.Storage.UnitTests/Saga/SagaPureReadTests.cs` | Read-only dispatch, in-place mutation, and atomic save plus completion |
| `tests/LiteBus.Storage.UnitTests/Saga/SagaOrchestratorRunnerTests.cs` | Step ordering, checkpointing, held and failed outcomes, completion, and wakeup scheduling |
| `tests/LiteBus.Storage.UnitTests/Saga/InMemorySagaStoreTests.cs` | Versions, atomic completion, typed keys, timestamps, query, and purge |
| `tests/LiteBus.Storage.IntegrationTests/Sqlite/Saga/` | SQLite store contract, WAL concurrency, and version 1 to version 2 upgrade |
| `tests/LiteBus.Storage.IntegrationTests/PostgreSql/` | PostgreSQL persistence, tenant isolation, orchestration depth, query, purge, and schema upgrade |
| `tests/LiteBus.Storage.IntegrationTests/EntityFrameworkCore/Saga/` | EF Core round trip, concurrency, purge, and ambient transaction join |
| `tests/LiteBus.Storage.IntegrationTests/Marten/MartenSagaStoreOperationsTests.cs` | Marten tenant isolation, query, purge, and concurrent completion |
| `tests/LiteBus.Outbox.UnitTests/Saga/SagaOutboxIntegrationTests.cs` | Outbox event sagas, delayed wakeups, supersede, cancel, and completed-saga suppression |
| `tests/LiteBus.Outbox.UnitTests/SagaOrchestratorTestHostTests.cs` | Fake clock holds, advance, and crash recovery through the test host |
| `tests/LiteBus.Extensions.UnitTests/Saga/` | Telemetry instrument names and tags, and the stuck-instance probe |
| `tests/LiteBus.Outbox.UnitTests/Saga/SagaOrchestratorDispatchTests.cs` | Trigger dispatch through the outbox and the event mediator, held wakeup resume from the checkpoint, per-tenant isolation, and unknown-definition ignore |
| `tests/LiteBus.Storage.UnitTests/Saga/SagaOrchestratorTelemetryTests.cs` | Started, step completed, held, completed, and faulted counters with their spans through a failed, held, resumed, and completed orchestration |

## Next

- [Saga Step Orchestrator](../catalog/saga/orchestrator.md)
- [Outbox Saga Integration](../catalog/saga/outbox-integration.md)
- [Saga Testing Host](../catalog/saga/testing.md)
- [Cookbook: Inbox saga with PostgreSQL](../getting-started/cookbook.md)
- [Architecture](../architecture/README.md): `IProcessorEnvelopeHook` orchestration model
