# Optimistic Concurrency

- **ID**: `saga.optimistic-concurrency`
- **Name**: Optimistic Concurrency
- **Maturity**: Extension
- **Summary**: Saga saves carry versions with conflict detection, safe completion retry, and explicit concurrency exceptions.

## What It Does

Every saga instance carries an optimistic lock version observed on load. `ISagaStore.SaveAsync`, `SaveAndCompleteAsync`, and `CompleteAsync` require `ExpectedVersion` on `SagaSaveItem` and `SagaCompleteItem`. When the versions do not match, the store throws `SagaConcurrencyException` with the failing `SagaCorrelation`.

After successful handler dispatch, `SagaProcessorHook` saves dirty state once with the version observed before dispatch. Dirty state covers both `SetState` replacement and in-place mutation detected against the JSON snapshot taken at load. A conflict propagates immediately because the hook cannot infer how to merge an arbitrary handler-owned state snapshot with a concurrent update. Replacing the newer row with the stale snapshot would report success while losing state.

When the handler calls `Complete()` and the scope is also dirty, the hook writes the final state and the completed status through one `SaveAndCompleteAsync` call at the observed version. The final state and the terminal status therefore land together or not at all.

Completion-only conflicts are different because completion is idempotent. The hook reloads the current version and retries completion up to 3 attempts. If another worker already completed the saga, the hook treats the requested completion as satisfied.

When you raise inbox `DispatcherConcurrency` above one, concurrent updates to the same correlation increase. The durable message id isolates active state, so concurrent handlers cannot overwrite one another inside the singleton execution context. Persistence still resolves conflicts through expected versions. Handlers must stay idempotent, because dirty conflicts resolve through the inbox failure policy or a later redelivery.

## Public Surface

| Surface | Package | Role |
| --- | --- | --- |
| `SagaConcurrencyException` | `LiteBus.Saga.Abstractions` | Signals a version mismatch during save, atomic save-and-complete, or complete |
| `SagaSaveItem<TState>.ExpectedVersion` | `LiteBus.Saga.Abstractions` | The optimistic version used for the save and atomic save-and-complete operations |
| `SagaCompleteItem.ExpectedVersion` | `LiteBus.Saga.Abstractions` | The optimistic version used for the completion operation |
| `SagaProcessorHook.AfterDispatchAsync(...)` | `LiteBus.Saga` | Propagates dirty conflicts, writes final state and completion in one call, and retries completion-only conflicts up to 3 attempts |
| `InMemorySagaStore`, `SqliteSagaStore`, `PostgreSqlSagaStore`, `EfCoreSagaStore<TContext>`, and `MartenSagaStore` | Saga storage packages | The concrete version-checking implementations |

## Packages

- `LiteBus.Saga.Abstractions`
- `LiteBus.Saga`
- One saga storage package: `LiteBus.Saga` for in-memory, or `LiteBus.Saga.Storage.Sqlite`, `LiteBus.Saga.Storage.PostgreSql`, `LiteBus.Saga.Storage.EntityFrameworkCore`, or `LiteBus.Saga.Storage.Marten` (durable version column)

## Requires

- `saga.processor-hook`
- `saga.store`, which provides a version-aware implementation.

## Invariants

- A handler failure before `AfterDispatchAsync` does not increment the stored version for that attempt.
- The insert uses expected version 0 on the first save from the hook after a new saga scope begins.
- Missing rows reject nonzero expected versions. Completed rows reject save or repeated completion.
- `Complete()` on a never-saved saga saves the initial snapshot before completing, so the row is created already completed instead of reporting a concurrency conflict.
- A dirty scope that also calls `Complete()` writes through `SaveAndCompleteAsync`, so the final state and the completed status share one expected version.
- In-memory completion uses an atomic compare-and-update operation.
- Dirty-state conflicts, including an atomic save-and-complete, propagate after one failed attempt.
- Completion-only conflicts reload and retry up to 3 attempts. They succeed at once when the row is already completed.

## Non-Goals

- The saga puts no distributed lock or lease on saga rows.
- The saga does not automatically merge conflicting handler mutations.
- The saga has no dead-letter reason separate from the inbox or outbox hook failure semantics.

## Observability

Saga concurrency does not emit dedicated meters.

Use the following instead:

- Log dirty-state `SagaConcurrencyException` with message id and saga definition id.
- Monitor inbox failed and dead-letter counts when dirty saga writes conflict.
- Compare `optimistic_lock_version` in PostgreSQL support queries after parallel worker incidents.

## References

- [Architecture](../../architecture/README.md)
- [processor-hook](processor-hook.md)
- [store](store.md)

## Test Coverage

### Covered Use Cases

#### `PostgreSqlSagaOrchestrationDepthTests.ProcessPendingAsync_parallel_workers_should_preserve_single_saga_version_increment`

- **Use case**: Concurrent workers racing on the same correlation produce a bounded version increment under optimistic locking.
- **Test kind**: Integration
- **Description**: Two increment messages run across four parallel processors with a handler delay gate.
- **Behavior**: A stale dirty save propagates `SagaConcurrencyException`. A worker that loaded after the first save may advance the next version normally.
- **Expected outcome**: The final state and version advance together. No message reports completion after losing its increment.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/PostgreSql/`.

#### `PostgreSqlSagaOrchestrationDepthTests.ProcessPendingAsync_two_workflow_steps_should_advance_single_saga_instance`

- **Use case**: Sequential saves advance the version monotonically without conflict.
- **Test kind**: Integration
- **Description**: A two-step workflow runs on one correlation.
- **Behavior**: The hook saves at version 0, then at version 1.
- **Expected outcome**: The final version is 2. The table column matches the loaded instance.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/PostgreSql/`.

#### `PostgreSqlSagaStoreConnectionTests.SaveAndLoad_under_load_should_not_exhaust_connection_pool`

- **Use case**: Repeated optimistic saves succeed under sequential load without version conflicts.
- **Test kind**: Integration
- **Description**: The test runs 40 sequential load and save cycles with an incrementing expected version.
- **Behavior**: The test runs optimistic updates through the direct store API.
- **Expected outcome**: The counter reaches 40 with no `SagaConcurrencyException`.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/PostgreSql/`.

#### `SagaProcessorHookTests.ParallelDispatches_WithSameCorrelation_IsolateScopeByMessageId`

- **Use case**: Two simultaneous messages for one saga retain separate active snapshots before versioned persistence.
- **Test kind**: Unit
- **Description**: Both flows attach to one singleton `SagaExecutionContext`, mutate different state values, and persist concurrently.
- **Behavior**: The first insert succeeds. The conflicting stale flow propagates `SagaConcurrencyException` without overwriting the winner.
- **Expected outcome**: Both flows retain independent state before save. One persists version 1. The other reports a conflict.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaPureReadTests.AfterDispatchAsync_WhenInPlaceChangeCombinesWithComplete_SavesAndCompletesAtomically`

- **Use case**: A final state change and completion commit under one expected version instead of two writes.
- **Test kind**: Unit
- **Description**: The handler mutates the loaded state in place and calls `Complete()`.
- **Behavior**: The hook detects the change and writes through `SaveAndCompleteAsync` at the version observed on load.
- **Expected outcome**: The row stores the final state already completed at the next version.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `InMemorySagaStoreTests`

- **Use case**: In-memory save and completion enforce the same expected-version contract as PostgreSQL.
- **Test kind**: Unit
- **Description**: Stale saves, nonzero first inserts, completed-row saves, missing completion, repeated completion, and concurrent completion are forced directly.
- **Behavior**: The store checks the existing immutable row and updates it atomically.
- **Expected outcome**: Exactly one concurrent completion succeeds. Every stale operation throws `SagaConcurrencyException`.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `PostgreSqlSagaStoreOperationsTests.CompleteAsync_ConcurrentWorkers_ShouldAllowOneCompletion`

- **Use case**: PostgreSQL completion uses one atomic version-checked update under concurrent workers.
- **Test kind**: Integration
- **Description**: Two direct store calls attempt to complete version 1 of the same row.
- **Behavior**: One update wins. The stale update reports `SagaConcurrencyException`.
- **Expected outcome**: One call succeeds. One reports a conflict. One completed row remains at version 2.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/PostgreSql/`.

#### `SagaProcessorHookTests.ProcessPendingAsync_ConcurrentCompletionRequests_ShouldCompleteSagaOnce`

- **Use case**: Two concurrent inbox dispatches request completion for the same loaded saga version.
- **Test kind**: Unit
- **Description**: A gated dispatcher calls `ISagaContext.Complete()` from two message-scoped flows with dispatcher concurrency 2.
- **Behavior**: The winning hook completes version 1. The losing hook reloads the completed row and treats completion as already satisfied.
- **Expected outcome**: Both inbox messages complete. The saga row is completed once at version 2.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaProcessorHookTests.AfterDispatchAsync_WhenCompletionConflictsWithActiveSaga_RetriesCurrentVersion`

- **Use case**: A completion request conflicts with a concurrent nonterminal saga update.
- **Test kind**: Unit
- **Description**: The store rejects the observed version. It then exposes the newer active version.
- **Behavior**: The hook reloads and retries completion against the current version.
- **Expected outcome**: Completion succeeds on the second attempt without replacing saga state.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaProcessorHookTests.AfterDispatchAsync_WhenEveryCompletionAttemptConflicts_ThrowsAfterThreeAttempts`

- **Use case**: Completion retry remains bounded under continuous concurrent writes.
- **Test kind**: Unit
- **Description**: Every version-checked completion attempt reports a conflict.
- **Behavior**: The hook reloads between attempts and stops after 3 completion writes.
- **Expected outcome**: `SagaConcurrencyException` propagates after 3 attempts.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

### Out-of-Scope Use Cases

- Distributed lock or lease on saga rows.
- Automatic merge of conflicting handler-owned state.
- Saga-specific dead-letter reason codes separate from inbox hook failure policy.
