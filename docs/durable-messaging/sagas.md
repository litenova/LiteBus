# Sagas

A saga keeps one durable state row for a multi-step order workflow across separate durable messages. This page shows how to register state, correlate messages, run ordered steps, and schedule wakeups for timeouts and retries.

Prerequisites: [Durable Inbox](inbox.md), [Transactional Outbox](outbox.md), and [Commands](../mediation/commands.md).

## Why and When to Use

An order fulfillment flow spans messages that arrive over minutes or hours: stock gets reserved, payment gets captured, a carrier picks up the parcel, and delivery gets confirmed. Each step arrives as its own durable message, and the handler for a later step needs the facts recorded by earlier steps. A saga stores those facts in one row keyed by the order, loads the row before dispatch, and saves it after a successful dispatch, so each handler reads and updates current workflow state instead of reconstructing it from other stores.

Use a saga when a workflow advances across durable messages and later handlers need earlier outcomes. Do not use one for a single-message handler, for branching or parallel-step logic, or for compensation. Branching, parallel fan-out, and compensation stay in application code. The step orchestrator supports one ordered list of steps with checkpoints, and nothing in LiteBus translates a failed step into compensating actions for you.

## Packages

| Package | Role |
| --- | --- |
| `LiteBus.Saga.Abstractions` | `ISagaContext`, `ISagaStore`, `ISagaScheduler`, orchestrator contracts |
| `LiteBus.Saga` | Processor hook, execution context, state registry, step orchestrator |
| `LiteBus.Saga.InboxIntegration` | `EnableSaga` on the inbox builder |
| `LiteBus.Saga.OutboxIntegration` | `EnableSaga` on the outbox builder and the wakeup scheduler |
| `LiteBus.Saga.Storage.PostgreSql` | PostgreSQL `ISagaStore` |
| `LiteBus.Saga.Storage.EntityFrameworkCore` | EF Core `ISagaStore` for an application context |
| `LiteBus.Saga.Storage.Sqlite` | SQLite `ISagaStore` |
| `LiteBus.Saga.Storage.Marten` | Marten document `ISagaStore` |
| `LiteBus.Saga.Extensions.OpenTelemetry` | Saga instrumentation and the stuck-instance probe |

Reference the inbox or outbox, command module, and one saga storage package for your composition. See [Package and Feature Index](../reference/packages.md) for the full inventory.

## Register on One Durable Axis

Saga registers as a child module of one durable axis through `EnableSaga`. Register it on the inbox or on the outbox, never both, because the saga module registers single bindings that a second registration conflicts with.

| Entry point | Adds | Use when |
| --- | --- | --- |
| `inbox.EnableSaga(...)` | Saga module and the command scope re-attach pre-handler | Handlers run as inbox commands |
| `outbox.EnableSaga(...)` | Saga module, the event scope pre-handler, and `ISagaScheduler` | Handlers run as outbox events, or an orchestrator schedules wakeups |

The processor hook serves both processors. The inbox entry point re-attaches saga scope inside in-process command mediation. The outbox entry point re-attaches scope inside outbox event dispatch, registers the wakeup scheduler, and registers the `SagaOrchestratorWakeup` contract. A composition that needs both nested command scope and scheduled wakeups cannot register both entry points. Use the outbox entry point and route inbox messages through handlers that do not depend on the nested command scope, schedule wakeups from application code through an outbox writer, or keep the inbox entry point.

The callback must select exactly one store. Select none and module build fails. Select a second store and registration throws `DurableStorageConfigurationException`.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `DefineState<TState>(id)` or `MapState<TState>(contract)` | Required | Build fails for a mapping with no state type |
| `MapContract(contract, id)` per extra contract | Required for each contract | That contract dispatches with no saga scope |
| `StartsWith` or `ContinuesWith` per message type | Optional, per contract | Falls back to envelope correlation |
| One `Use*Storage` call | Required | Build fails with a storage-required error |

## Define State and Correlate Messages

A saga row is identified by the saga definition identifier, the correlation identifier, and the optional tenant identifier. `DefineState<TState>(id)` registers one state type under one stable definition identifier. `RegisterState<TState>(id)` is an alias for the same call. `MapContract(contractName, id)` maps an additional contract to a defined state, and `MapState<TState>(contractName)` registers the definition and the mapping with one identifier for single-contract workflows. Module build fails when a mapped definition or a business-key registration names a definition with no registered state type, so a misspelled identifier fails at startup instead of leaving the saga inactive.

Business-key correlation reads the workflow key from the message payload. A starter creates the row when no row exists for the key and continues an existing row otherwise, so two envelopes with different trace correlation identifiers converge on one row. A continuer advances an existing row only. A continuer message with no row is skipped and logged at debug level. A selector that returns a blank key leaves saga scope inactive for that dispatch. A selector that throws surfaces to the processor retry policy.

```csharp
liteBus.AddInbox(inbox =>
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
        saga.StartsWith<AdvanceOrderSagaCommand>("order-workflow", command => command.OrderId.ToString());
        saga.ContinuesWith<CompleteOrderSagaCommand>("order-workflow", command => command.OrderId.ToString());
        saga.UseInMemoryStorage();
    });
});
```

Envelope correlation covers contracts with no business-key registration. The hook reads the correlation identifier from `MessageTrace.Correlated`, `MessageTrace.Workflow`, or `MessageTrace.Distributed` on the accepted or enqueued item:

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

A message with no correlation and no business-key registration dispatches normally with saga scope inactive, so `ISagaContext.IsActive` is false. LiteBus never generates a correlation identifier. The application supplies it, or business-key correlation derives it from the message body. The tenant identifier participates in the storage key. An omitted tenant predicate on `SagaQueryFilter` and `SagaPurgeFilter` includes every tenant, and an explicit blank predicate selects unscoped rows.

## Write Handlers with ISagaContext

Inject `ISagaContext` and mutate state during dispatch. Saga handlers are standard `ICommandHandler<TCommand>` or `IEventHandler<TEvent>` implementations registered through the matching module:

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
        state.Reserved = true;
        state.Step++;
        _sagaContext.SetState(state);
        return Task.CompletedTask;
    }
}
```

Reading state never marks the scope changed, so reading and then calling `Complete()` completes the saga. In-place mutations of the returned instance persist without `SetState()` because the hook compares the serialized form against the load snapshot. A dispatch that only reads state saves nothing. When no scope is active, `GetState`, `SetState`, `Complete`, and `SetStatus` throw `InvalidOperationException`.

Complete the workflow in the handler that performs the final step. A state change and `Complete()` in one dispatch write atomically through `ISagaStore.SaveAndCompleteAsync`, so the final state and the completed status land in one optimistic-concurrency write:

```csharp
var state = _sagaContext.GetState<OrderSagaState>();
state.Captured = true;
_sagaContext.SetState(state);
_sagaContext.Complete();
```

Both completion paths store a null reason. A completed saga keeps no hold reason, and a status set during the completing dispatch does not override the completed status. When `Complete()` is the first saga interaction for a correlation, the hook saves the initial state snapshot first and then completes the new row.

Declare an interim lifecycle state with `SetStatus(SagaStatus status, string? reason = null)`. The status persists together with a state change in the same store write. A status change in a read-only dispatch persists nothing.

```csharp
_sagaContext.SetStatus(SagaStatus.Waiting, "awaiting-payment");
```

| Status | Meaning |
| --- | --- |
| `Running` | The workflow is progressing. Default for a new row. |
| `Waiting` | Paused until an external message arrives. Written by `SetStatus` only. |
| `Held` | Waiting on a retry delay or operator attention, with the reason stored. |
| `Completed` | Terminal. `SagaInstance.IsCompleted` reads from this value. |
| `Faulted` | Ended with a failure. The orchestrator skips a faulted row. |

## Failure Semantics and Duplicate Suppression

The store records only the last applied message identifier on the row (`SagaInstance<TState>.LastAppliedMessageId`). Redelivery of that exact message skips dispatch. Redelivery of an older message after a newer message advanced the row runs the handler again, because the stored marker no longer matches. Duplicate suppression is per message identifier, not per business intent. Handlers with external side effects add their own idempotency. See [Command Idempotency](../policies/idempotency.md).

| Scenario | Behavior |
| --- | --- |
| Handler throws | Dispatch fails. No saga state saves for that attempt. |
| Handler succeeds, `SetState` called | State saves with optimistic concurrency. A stale version throws `SagaConcurrencyException`. |
| State change plus `Complete()` | One `SaveAndCompleteAsync` write persists both. |
| `Complete()` with no state change | Reloads and retries up to 3 attempts. Already completed counts as success. |
| `Complete()` as first interaction | Hook saves the initial snapshot, then completes the new row. |
| Dirty-state concurrency conflict | Propagates. The hook never reloads over concurrent state. |
| Redelivery of the last applied message | Dispatch skips. No handler runs, no state changes. |
| Redelivery of an older message | Handler runs again. Add handler-level idempotency. |
| Completed saga receives a message | Dispatch runs with inactive scope. No saga mutation. |
| Faulted saga receives a message | Scope opens. The orchestrator skips the row. |

`SagaProcessorHook` serializes active dispatches for the same tenant, definition, and correlation inside one process with a per-correlation gate. Store optimistic concurrency remains the cross-process fence, and a lost race surfaces as `SagaConcurrencyException` instead of a silent overwrite. Correlation serialization is not message ordering. Inbox leasing is FIFO-like by creation time, and equal timestamps, retries, and multiple workers prevent a strict FIFO guarantee. See [Ordering and Paged Fan-Out](ordering-and-fan-out.md).

Saga persistence is a separate write from durable terminal state by default. During dispatch the handler runs, the hook saves or completes saga state after a successful dispatch, and inbox or outbox terminal persistence runs after the hooks. A process crash between the saga write and the terminal write leaves the saga advanced and the message retryable. Design handlers for at-least-once delivery.

## Run Ordered Steps with an Orchestrator

`AddOrchestrator<TOrchestrator, TState, TTrigger>()` registers a single-row workflow that sends participant commands in dependency order, checkpoints every completed step, and holds itself with a scheduled wakeup when a step cannot finish. The orchestrator implements `ISagaOrchestrator<TState, TTrigger>` and supplies a stable `SagaDefinitionId`, a `CorrelationKey` selector, `CreateInitialState`, the ordered `Steps`, and `CompleteAsync`, which runs once after every step completes:

```csharp
public sealed class OrderFulfillmentState
{
    public string OrderId { get; set; } = string.Empty;
    public decimal Amount { get; set; }
}

public sealed class OrderFulfillmentOrchestrator : ISagaOrchestrator<OrderFulfillmentState, OrderSubmitted>
{
    public string SagaDefinitionId => "order-fulfillment";

    public string CorrelationKey(OrderSubmitted trigger) => trigger.OrderId.ToString();

    public OrderFulfillmentState CreateInitialState(OrderSubmitted trigger)
    {
        return new OrderFulfillmentState { OrderId = trigger.OrderId.ToString() };
    }

    public IReadOnlyList<SagaStep<OrderFulfillmentState>> Steps =>
    [
        new SagaStep<OrderFulfillmentState>(
            "reserve-stock",
            async (state, mediator, cancellationToken) =>
            {
                await mediator.SendAsync(
                    new ReserveStockCommand(state.OrderId),
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                return new StepOutcome.Completed();
            },
            []),
        new SagaStep<OrderFulfillmentState>(
            "charge-payment",
            async (state, mediator, cancellationToken) =>
            {
                await mediator.SendAsync(
                    new ChargePaymentCommand(state.OrderId),
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                return new StepOutcome.Completed();
            },
            ["reserve-stock"])
    ];

    public async Task CompleteAsync(
        OrderFulfillmentState state,
        ICommandMediator commands,
        CancellationToken cancellationToken)
    {
        await commands.SendAsync(
            new MarkOrderFulfilledCommand(state.OrderId),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
```

Register the orchestrator inside the saga callback. Registration validates the step graph at build time: a repeated key, a missing `After` target, or a cycle fails composition with `DurableStorageConfigurationException`. An identical repeat for the same definition is a no-op. A different orchestrator type for an owned definition fails composition and names both sources.

```csharp
outbox.EnableSaga(saga =>
{
    saga.AddOrchestrator<OrderFulfillmentOrchestrator, OrderFulfillmentState, OrderSubmitted>();
    saga.UsePostgreSqlStorage(postgres => postgres.UseConnectionString(connectionString));
});
```

Each `SagaStep<TState>` carries a stable `Key`, a `RunAsync` body, and an `After` list of step keys that must complete first. The runner orders steps so every `After` edge holds and keeps registration order between independent steps. In each pass a step runs only when every step its `After` list names is `Completed`, from an earlier pass or earlier in the same pass. A step whose dependency is not completed is skipped: its checkpoint stays as it was, no command is sent, and it adds no retry delay. Steps without dependencies still run in the same pass.

| Step outcome | Runner action |
| --- | --- |
| `StepOutcome.Completed` | Checkpoints the step. Later passes skip it. |
| `StepOutcome.Held(reason, retryAfter)` | Records `Held`. Schedules a wakeup after the delay. |
| `StepOutcome.Failed(error, retryAfter)` | Records `Failed`. Schedules a wakeup after the delay. |
| `StepOutcome.Faulted(error, reason)` | Persists saga status `Faulted`, cancels the wakeup, stops. |

A thrown step exception maps to `Failed` with a one-hour default delay. Progress persists as `SagaOrchestration<TState>` state under the orchestrator definition identifier. Each step record carries its key, a `SagaStepStatus` of `Pending`, `Completed`, `Held`, `Failed`, or `Faulted`, a reason, and a completion timestamp. The trigger registers a business-key starter from `CorrelationKey`, so trigger messages with different trace identifiers converge on one row.

One pass loads the row by definition, correlation key, and tenant, or creates it from `CreateInitialState`. A completed or faulted row starts no pass. The runner executes the runnable steps in order, each inside its own root mediation scope, and checkpoints each step that ran. When no open step remains, it runs `CompleteAsync`, writes the final state and completed status through `SaveAndCompleteAsync`, and cancels the scheduled wakeup. When open steps remain, it schedules a `SagaOrchestratorWakeup` after the smallest `retryAfter` among the steps that ran and did not complete, and saves the row as `SagaStatus.Held` with the first open step reason. A scheduling failure leaves the saga in its previous state instead of held with no wakeup. Passes for one correlation serialize behind an in-process gate covering trigger and wakeup passes. A pass that loses an optimistic-concurrency race reloads and retries up to 3 attempts. Completion is at-least-once across processes, so participant commands must be idempotent.

`AddOrchestrator` registers one trigger handler per orchestrator and one shared wakeup handler. A trigger delivered by the outbox, or published through the event mediator, reaches `RunTriggerAsync` with no application handler. A delivered wakeup reaches `ResumeAsync`. The tenant comes from the processed envelope correlation, or from the ambient execution identity when the trigger arrives without an envelope. A wakeup that names a missing row is logged at debug level and skipped. A wakeup for an unknown definition is ignored. Register the outbox contract of your trigger event in application code. `EnableSaga()` on the outbox builder registers the wakeup contract.

An orchestrator requires an `ISagaStore`, `ISagaScheduler` from the outbox integration, and `ICommandMediator` from the command module. A missing scheduler or contract reader fails composition with a message naming the port. A missing store or command mediator fails at runner resolution with `LiteBusConfigurationException` naming the missing port.

## Schedule Wakeups and Timeouts

`ISagaScheduler` schedules a message through the outbox after a delay and cancels it by schedule key. `SagaOutboxModule` registers the scheduler as a singleton when you call `EnableSaga` on the outbox builder. Use it for payment timeouts, carrier check-ins, and retry pauses that survive a process restart:

```csharp
await scheduler.ScheduleAfterAsync(
    new OrderTimeout(orderId),
    TimeSpan.FromHours(24),
    $"order-timeout:{orderId}",
    cancellationToken).ConfigureAwait(false);

await scheduler.CancelScheduledAsync($"order-timeout:{orderId}", cancellationToken).ConfigureAwait(false);
```

A scheduled wakeup is an ordinary outbox event. The scheduler stamps delayed visibility, a schedule-key idempotency key, and the schedule trace on the envelope. Scheduling the same key again removes its pending rows before the replacement enqueues, so a superseded key never delivers. Cancelling a key removes its pending rows, and cancelling an unknown key is a no-op. A leased row cannot be removed, so a wakeup leased before a cancel can still deliver once. The outbox scope pre-handler suppresses that delivery when its saga is already completed. A negative delay throws `ArgumentOutOfRangeException` before anything enqueues.

Tenant propagation follows the message. For an orchestrator wakeup, the scheduler stamps the tenant carried on the wakeup. For any other message, it stamps the tenant from the ambient execution identity, or unscoped when no tenant is present. The outbox scope pre-handler then re-attaches saga scope from the envelope correlation inside the root mediation that in-process dispatch creates, so event handlers see the state the processor hook loaded.

The scheduler needs an outbox storage adapter that registers `IOutboxMessageQuery` and `IOutboxPurgeStore`. The in-memory, SQLite, PostgreSQL, and EF Core outbox stores register both. There is no cron host and no timer independent of the outbox processor. A wakeup becomes due only when the outbox processor runs.

Cancel the timeout when the workflow completes or faults. The orchestrator cancels its own wakeup on completion and on a faulted step. Application scheduled wakeups stay your responsibility, and the completed-saga suppression covers a wakeup that survives the race.

## Select a Storage Adapter

Select exactly one store in the saga callback. Store packages ship schema version 2 for SQLite and PostgreSQL, created or upgraded on startup where the builder enables it.

```csharp
saga.UsePostgreSqlStorage(postgres => postgres.UseDataSource(dataSource));
saga.UseSqliteStorage(sqlite => sqlite.UseConnectionString("Data Source=orders.db"));
saga.UseEntityFrameworkCoreStorage<AppDbContext>(options =>
{
    options.SchemaName = "app";
    options.TableName = "saga_states";
});
saga.UseMarten();
saga.UseInMemoryStorage();
```

| Store | Package | Notes |
| --- | --- | --- |
| PostgreSQL | `LiteBus.Saga.Storage.PostgreSql` | Default table `litebus_saga_instances` in schema `public` |
| SQLite | `LiteBus.Saga.Storage.Sqlite` | Default table `litebus_sagas`. Schema diagnostic `saga.sqlite.schema` |
| EF Core | `LiteBus.Saga.Storage.EntityFrameworkCore` | Application-owned migration. Default table `litebus_saga_states` |
| Marten | `LiteBus.Saga.Storage.Marten` | You register Marten. LiteBus resolves `IDocumentStore` |
| In-memory | `LiteBus.Saga` | Process memory. Tests and local hosts. |

PostgreSQL startup validation is opt-in on saga storage, unlike the inbox and outbox PostgreSQL stores. `PostgreSqlSagaStoreOptions.ValidateSchemaCreationOnStartup` has no builder method. Set it through `UseOptions` when a migration owns the schema, or call `DisableSchemaInitialization()` with the same intent. The SQLite builder exposes `UseConnectionFactory`, `UseConnection`, `UseConnectionOptions`, `EnsureSchemaCreationOnStartup()`, and `DisableSchemaInitialization()`. The EF Core store resolves `IDbContextFactory<TContext>` and creates one context per operation, and a store constructed with a scoped context joins the open transaction on that context. The Marten store persists one document per instance with Marten optimistic concurrency mapped to `SagaConcurrencyException`.

For application code that runs inside an ambient transaction, the PostgreSQL and SQLite saga builders expose `EnableAmbientTransactionProvider()` for a scoped transactional store, and an EF Core store constructed with a scoped `TContext` joins the context transaction. The singleton store the processor hook resolves stays unchanged, so one transaction spanning the hook saga write and the terminal write still needs application coordination. See [Transactional Writes](transactional-writes.md).

## Evolve State Shape and Bound Retention

Saga state JSON carries no schema version. Renaming the state class or a property is silent, unknown members are ignored, and missing members take defaults, so an older row can deserialize into an object that looks valid and has lost fields. A changed property type fails deserialization with a typed `MessageSerializationException`. Keep a `Version` property in the state class and upgrade rows in the handler:

```csharp
public sealed class OrderSagaState
{
    public int Version { get; set; } = 2;
    public int Step { get; set; }
    public bool Reserved { get; set; }
    public bool Captured { get; set; }
}
```

```csharp
var state = _sagaContext.GetState<OrderSagaState>();

if (state.Version < 2)
{
    state.Version = 2;
    _sagaContext.SetState(state);
}
```

For an orchestrated workflow, keep migration logic inside `TState` so the wrapper state and step checkpoints keep their shape.

Operate the store through `ISagaStore`. `LoadAsync` returns the row or null. `SaveAsync` and `SaveAndCompleteAsync` write with an expected version and throw `SagaConcurrencyException` on a stale version. `CompleteAsync` marks completion and clears the stored reason. `QueryAsync` returns summaries filtered by definition, correlation, tenant, completion, or status, with `SagaQueryFilter.Take` defaulting to 100. `PurgeAsync` deletes the oldest matches first when `Take` is set. A purge with no predicate and no `Take` throws `ArgumentException`, and a zero or negative `Take` throws `ArgumentOutOfRangeException`:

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

## Find Stuck Instances

`SagaStuckInstancesDiagnosticCheck` in `LiteBus.Saga.Extensions.OpenTelemetry` queries the store for `Held` and `Running` rows older than the configured age and reports under the probe name `saga.stuck`. Register it as a diagnostic check so the host manifest runs it with the other probes. The probe returns `Degraded` when any row exceeds its age and `Unhealthy` when no `ISagaStore` is registered. `SagaStuckInstancesOptions.HeldAge` defaults to one hour, `RunningAge` defaults to 24 hours, and `Take` defaults to 100 rows per status. Each scan reads the oldest-updated rows first and reports truncation when a scan filled its row limit, so you can tell a complete scan from a bounded one.

Telemetry uses the `LiteBus.Saga` activity source and meter. The runner and the hook record started, step completed, held, completed, and faulted counters with saga and step spans. Subscribe through `AddLiteBusSagaInstrumentation()` and `AddLiteBusSagaMetrics()` from the OpenTelemetry package. See [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md).

## Next

- [Ordering and Paged Fan-Out](ordering-and-fan-out.md) for lease order, per-correlation serialization, and page-at-a-time fan-out.
- [Transactional Writes](transactional-writes.md) for ambient transaction stores and EF Core enlistment.
- [Transactional Outbox](outbox.md) for scheduled visibility, dispatch, and processor options behind wakeups.
