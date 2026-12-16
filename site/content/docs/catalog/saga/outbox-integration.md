# Outbox Saga Integration

- **ID**: `saga.outbox-integration`
- **Name**: Outbox saga integration
- **Maturity**: Extension
- **Summary**: The integration registers saga modules, the outbox event scope pre-handler, the wakeup scheduler, and the completed-saga suppression hook on the outbox module builder.

## What It Does

`OutboxModuleBuilder.EnableSaga(configure)` is the entry point for outbox-hosted saga. It registers two children: `SagaModule` (hook, execution context, state registry, selected store, and any orchestrator runners) and `SagaOutboxModule`.

`SagaOutboxModule` registers `ISagaScheduler` as `SagaScheduler`, registers `SagaOutboxEventScopePreHandler` as an `IProcessorEnvelopeHook` singleton, and adds it to the message registry. The pre-handler has two roles:

- It re-attaches the saga scope inside the fresh root mediation that in-process outbox dispatch creates, so event handlers see the state the processor hook loaded.
- It suppresses a scheduled wakeup whose saga is already completed, because superseded and cancelled keys never reach dispatch and only the completion case survives to the hook.

Saga integrates as a child module of outbox configuration, which preserves dependency role rules. Saga core does not reference outbox abstractions on public surfaces. The integration package connects the outbox and saga builders.

The callback must select exactly one store. Use `UseInMemoryStorage()`, `UseSqliteStorage(...)`, `UsePostgreSqlStorage(...)`, `UseEntityFrameworkCoreStorage<TContext>(...)`, `UseMarten(...)`, or `SagaModuleBuilder.RegisterStorage(...)` for a custom `ISagaStorageModule`.

Register saga on only one durable axis. A composition that needs inbox command sagas selects the inbox entry point instead, because the saga module registers single bindings that a second registration conflicts with.

## Scheduled Wakeups

`ISagaScheduler` schedules a message through the outbox after a delay and cancels it by a stable key:

```csharp
await scheduler.ScheduleAfterAsync(
    new OrderTimeout(orderId),
    TimeSpan.FromHours(24),
    $"order-timeout:{orderId}",
    cancellationToken).ConfigureAwait(false);

await scheduler.CancelScheduledAsync($"order-timeout:{orderId}", cancellationToken).ConfigureAwait(false);
```

The scheduler needs an outbox writer and an outbox storage adapter that registers `IOutboxMessageQuery` and `IOutboxPurgeStore`. The in-memory, SQLite, PostgreSQL, and EF Core outbox stores register both.

A scheduled wakeup is an ordinary outbox event. The scheduler stamps `MessageVisibility.After(delay)`, an idempotency key with the `saga-schedule:` prefix, and a schedule causation id on the envelope. Scheduling the same key again removes its pending rows before enqueueing the replacement, so a superseded key never delivers. Cancelling a key removes its pending rows. A leased row cannot be removed, so a wakeup leased just before a cancel can still deliver once; the pre-handler suppresses it when its saga is already completed.

## Public Surface

| Surface | Package | Role |
| --- | --- | --- |
| `OutboxModuleBuilder.EnableSaga(Action<SagaModuleBuilder>)` | `LiteBus.Saga.OutboxIntegration` | Main saga registration entry point on the outbox builder |
| `ISagaScheduler` | `LiteBus.Saga.Abstractions` | Schedules a delayed message and cancels it by key |
| `SagaScheduler` | `LiteBus.Saga.OutboxIntegration` | The outbox-backed `ISagaScheduler` implementation |
| `SagaOutboxModule` | `LiteBus.Saga.OutboxIntegration` | Registers the scope pre-handler and the scheduler |
| `SagaOutboxEventScopePreHandler` | `LiteBus.Saga.OutboxIntegration` | Re-attaches the event scope and suppresses completed-saga wakeups |
| `SagaScheduleMarker` | `LiteBus.Saga.OutboxIntegration` | The causation and idempotency marker that identifies a scheduled wakeup |

## Packages

- `LiteBus.Saga.OutboxIntegration`
- `LiteBus.Saga` (transitive through module registration)
- One saga storage package and one outbox storage package

## Requires

- The outbox module with the processor enabled (`outbox.*` axis).
- An outbox storage adapter that registers `IOutboxMessageQuery` and `IOutboxPurgeStore`.
- `saga.state-registration`, which the configure callback sets up.
- The command module when an orchestrator sends participant commands.

## Invariants

- `EnableSaga()` must be called on the outbox module builder. There is no top-level registry shortcut.
- When storage is missing or selected twice, composition fails.
- Registering saga on both the inbox and the outbox fails composition.
- A repeat schedule of the same key removes the pending rows before the replacement is enqueued.
- A cancelled key removes its pending rows and never delivers, except for a row that is already leased (`Publishing`).
- A wakeup that is already leased can deliver once after a cancel. It is suppressed before the dispatcher runs when its saga is completed.
- Outbox processor options such as `BatchSize`, `LeaseDuration`, and `DispatcherConcurrency` apply unchanged.

## Non-Goals

- The integration does not provide the inbox command scope pre-handler. Use `LiteBus.Saga.InboxIntegration` for that.
- The integration does not provide cron scheduling or a timer independent of the outbox processor.
- The integration does not register outbox storage or dispatch. The application composes those separately.

## Observability

The integration uses outbox processor observability. There is no separate manifest entry or meter for `EnableSaga()`.

Use the following instead:

- Use outbox processor counters for dispatch outcomes.
- Log schedule keys and wakeup due times at the application edge.
- Use the `saga.stuck` probe to find held instances whose wakeup did not arrive.

## References

- [Architecture](../../architecture/README.md)
- [Dependency graph](../../architecture/dependency-graph.md)
- [inbox-integration](inbox-integration.md)
- [orchestrator](orchestrator.md)
- [store](store.md)

## Test Coverage

### Covered Use Cases

#### `SagaOutboxIntegrationTests.OutboxEvent_WhenSagaMapped_ShouldStartSagaWithoutInbox`

- **Use case**: An outbox event with a mapped contract starts a saga without any inbox involvement.
- **Test kind**: Unit
- **Description**: The test composes outbox storage, in-process dispatch, and `EnableSaga` with an in-memory store.
- **Behavior**: The event runs through the processor hook and the outbox event scope pre-handler.
- **Expected outcome**: The saga row exists with the handler mutation.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

#### `SagaOutboxIntegrationTests.ScheduledWakeup_WhenDelayHasNotElapsed_ShouldArriveOnlyAfterDelay`

- **Use case**: A scheduled wakeup is invisible to the dispatcher until its visibility delay elapses.
- **Test kind**: Unit
- **Description**: The test schedules a wakeup and advances a manual clock in steps.
- **Behavior**: Outbox visibility gates delivery.
- **Expected outcome**: The wakeup dispatches only after the delay.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

#### `SagaOutboxIntegrationTests.ScheduledWakeup_WhenKeySuperseded_ShouldDeliverOnlyReplacement`

- **Use case**: Scheduling the same key twice delivers only the replacement.
- **Test kind**: Unit
- **Description**: The test schedules two messages under one key.
- **Behavior**: The second schedule removes the pending row of the first.
- **Expected outcome**: Only the replacement message dispatches.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

#### `SagaOutboxIntegrationTests.ScheduledWakeup_WhenKeyCancelled_ShouldNeverDeliver`

- **Use case**: A cancelled schedule key never delivers.
- **Test kind**: Unit
- **Description**: The test schedules a wakeup and cancels the key before the delay elapses.
- **Behavior**: Cancel removes the pending row.
- **Expected outcome**: No message dispatches.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

#### `SagaOutboxIntegrationTests.ScheduledWakeup_WhenSagaCompleted_ShouldNeverDeliver`

- **Use case**: A wakeup that survives a race is suppressed once its saga is completed.
- **Test kind**: Unit
- **Description**: The test completes the saga, then lets the wakeup become due.
- **Behavior**: The pre-handler reads the saga row and marks the wakeup suppressed.
- **Expected outcome**: The handler does not run.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

#### `SagaOutboxIntegrationTests.ScheduleAfterAsync_WhenDelayIsNegative_ShouldThrow`

- **Use case**: A negative delay is rejected before anything is enqueued.
- **Test kind**: Unit
- **Description**: The test calls `ScheduleAfterAsync` with a negative delay.
- **Behavior**: The scheduler validates the delay.
- **Expected outcome**: The scheduler throws `ArgumentOutOfRangeException`.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

### Untested Use Cases

| Use case | Supported? | Gap | Suggested test kind | Priority |
| --- | --- | --- | --- | --- |
| A leased wakeup surviving a cancel and being suppressed after completion | Yes | The completion suppression case is tested without a real lease race | Integration | Low |
| Registering saga on both the inbox and the outbox fails composition | Yes | Not tested | Unit | Low |

### Out-of-Scope Use Cases

- Cron or timer scheduling outside the outbox processor.
- Providing the inbox command scope pre-handler from the outbox package.
