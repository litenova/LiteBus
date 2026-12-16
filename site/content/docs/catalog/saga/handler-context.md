# Handler Saga Context

- **ID**: `saga.handler-context`
- **Name**: Handler saga context
- **Maturity**: Extension
- **Summary**: An injected ambient API lets command or event handlers read and mutate correlated saga state during durable dispatch.

## What It Does

`ISagaContext` is the handler-facing surface for saga. When a saga scope is active, handlers call `GetState<TState>()` to read the current snapshot. They call `SetState(state)` to replace the state for the post-dispatch save. They call `Complete()` to mark the workflow terminal after dispatch succeeds. They call `SetStatus(status, reason)` to record a lifecycle state such as `Waiting` or `Held`.

Reading state never marks the scope as changed. In-place mutations of the returned instance persist without `SetState`, because the hook compares the serialized state with the snapshot taken at load. A dispatch that only reads state saves nothing.

A state change combined with `Complete()` in one dispatch is persisted atomically through `ISagaStore.SaveAndCompleteAsync`. When `Complete()` is the first save for a correlation, the hook saves the initial snapshot and then completes the new row, so the saga is created already completed.

A status change is persisted together with a state change. A status change alone, with no state change, writes nothing. A completion-only write sets `Completed` and clears the stored reason, so it does not persist a status set in that dispatch.

When the envelope has no correlation and no business-key registration, the contract is unmapped, the saga instance is already completed, or the message was already applied (redelivery marker match), `IsActive` is false. The handler still runs for a new message on a completed saga. A false `IsActive` only disables saga state access, so handlers should guard mutations with `IsActive`.

`SagaExecutionContext` implements `ISagaContext` as a singleton with one scope per durable message id. The persisted saga key remains `SagaCorrelation`. The message key only isolates active dispatch snapshots in memory. The same singleton instance serves the processor hook and handlers.

Saga handlers are standard `ICommandHandler<TCommand>` or `IEventHandler<TEvent>` implementations that optionally inject `ISagaContext`.

## Public Surface

| Surface | Package | Role |
| --- | --- | --- |
| `ISagaContext.IsActive` | `LiteBus.Saga.Abstractions` | Tells whether the current dispatch has an active saga scope |
| `ISagaContext.Correlation` | `LiteBus.Saga.Abstractions` | The active `SagaCorrelation`, null when inactive |
| `ISagaContext.GetState<TState>()` | `LiteBus.Saga.Abstractions` | Reads the active state snapshot and throws when inactive |
| `ISagaContext.SetState<TState>(...)` | `LiteBus.Saga.Abstractions` | Marks state dirty for persistence in `AfterDispatchAsync` |
| `ISagaContext.Complete()` | `LiteBus.Saga.Abstractions` | Marks the scope for the completion persist path |
| `ISagaContext.SetStatus(SagaStatus, string?)` | `LiteBus.Saga.Abstractions` | Records the lifecycle state and optional reason for the next persist |
| `SagaExecutionContext` registration | `LiteBus.Saga` | Singleton context exposed as `ISagaContext`, registered by `SagaModule` |

## Packages

- `LiteBus.Saga.Abstractions`
- `LiteBus.Saga`

## Requires

- `saga.processor-hook`, which activates the scope.
- `saga.inbox-command-scope` for nested in-process inbox command mediation, or `saga.outbox-integration` for outbox event dispatch.
- The command module for command handlers, or the event module for event handlers.

## Invariants

- When no scope is active, `GetState`, `SetState`, `Complete`, and `SetStatus` throw.
- `SetState` and `Complete` in the same dispatch save and complete in one optimistic write. Do not split the final state change and the completion across two messages.
- Completion clears the stored reason, so a status reason set in the completing dispatch is not persisted on the completed row.
- Handlers must be idempotent under at-least-once durable redelivery. Always read current state before mutating.
- State types must be a `class` with a parameterless constructor (the `new()` constraint).

## Non-Goals

- The saga does not expose the store directly to handlers. Use `ISagaContext` only.
- The saga does not auto-advance workflow steps from `ISagaContext`. Use `saga.orchestrator` for ordered participant steps.
- The context is not available on direct mediator calls outside durable dispatch.

## Observability

`ISagaContext` itself has no meters, activities, or structured logging.

Use the following instead:

- Add application logging inside handlers when `IsActive` is false unexpectedly.
- Use inbox or outbox processor metrics for redelivery counts when handlers are not idempotent.
- Use the store `QueryAsync` to inspect persisted state after dispatch.

## References

- [Architecture](../../architecture/README.md)
- [processor-hook](processor-hook.md)
- [inbox-command-scope](inbox-command-scope.md)
- [orchestrator](orchestrator.md)

## Test Coverage

### Covered Use Cases

#### `SagaProcessorHookTests.ProcessPendingAsync_PersistsSagaStateAfterSuccessfulDispatch`

- **Use case**: The handler reads and mutates state through `ISagaContext` during inbox dispatch.
- **Test kind**: Unit
- **Description**: The `SagaMutatingDispatcher` handler checks `IsActive` and calls `GetState` and `SetState`.
- **Behavior**: Inbox dispatch runs in-process with an active saga scope.
- **Expected outcome**: The persisted state reflects the handler increment.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaPureReadTests.AfterDispatchAsync_WhenDispatchOnlyReadsState_SkipsSave`

- **Use case**: A handler that observes state through `GetState` without changing it performs no save.
- **Test kind**: Unit
- **Description**: The handler reads the snapshot and returns it unchanged.
- **Behavior**: After dispatch, the serialized state matches the load snapshot.
- **Expected outcome**: The hook saves nothing and creates no row for the new saga.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaPureReadTests.AfterDispatchAsync_WhenStateChangesInPlace_PersistsWithoutSetState`

- **Use case**: When the handler mutates the `GetState` instance in place, the change persists without `SetState`.
- **Test kind**: Unit
- **Description**: The handler sets a property on the returned state object.
- **Behavior**: The serialized state differs from the load snapshot, so the hook saves.
- **Expected outcome**: The stored row carries the mutation at version 1.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaPureReadTests.AfterDispatchAsync_WhenInPlaceChangeCombinesWithComplete_SavesAndCompletesAtomically`

- **Use case**: An in-place change combined with `Complete()` persists in one write.
- **Test kind**: Unit
- **Description**: The handler mutates state in place and calls `Complete()` in one dispatch.
- **Behavior**: The hook detects the change and routes the write through `SaveAndCompleteAsync`.
- **Expected outcome**: The row stores the final state already completed.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `PostgreSqlSagaInboxEndToEndTests.ProcessPendingAsync_with_EnableSaga_should_persist_state_in_postgresql`

- **Use case**: The handler context persists state through the PostgreSQL-backed saga store.
- **Test kind**: Integration
- **Description**: `AdvanceOrderSagaCommandHandler` uses `ISagaContext` in full composition.
- **Behavior**: The test dispatches a single correlated command.
- **Expected outcome**: The PostgreSQL row matches the handler mutation.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/PostgreSql/`.

#### `PostgreSqlSagaOrchestrationDepthTests.ProcessPendingAsync_two_workflow_steps_should_advance_single_saga_instance`

- **Use case**: The handler context accumulates state across two correlated dispatches.
- **Test kind**: Integration
- **Description**: The multi-step workflow handler mutates flags and the step counter.
- **Behavior**: Two inbox messages share the same correlation.
- **Expected outcome**: The final state has both workflow flags and `Step == 2`.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/PostgreSql/`.

### Out-of-Scope Use Cases

- Direct mediator calls outside inbox or outbox dispatch.
- Advancing workflows automatically through `ISagaContext`.
- Handlers accessing `ISagaStore` directly.
