# Saga Step Orchestrator

- **ID**: `saga.orchestrator`
- **Name**: Saga Step Orchestrator
- **Maturity**: Extension
- **Summary**: A single-row workflow runner that sends participant commands in dependency order, checkpoints every completed step, and resumes itself through a scheduled wakeup.

## What It Does

`SagaModuleBuilder.AddOrchestrator<TOrchestrator, TState, TTrigger>()` registers one orchestrator for one saga definition. The orchestrator implements `ISagaOrchestrator<TState, TTrigger>` and defines:

- `SagaDefinitionId`, the stable definition identifier that owns the orchestration rows.
- `CorrelationKey(TTrigger)`, the business key that identifies one workflow instance.
- `CreateInitialState(TTrigger)`, the state stored with a new instance.
- `Steps`, the ordered `SagaStep<TState>` records.
- `CompleteAsync(TState, ICommandMediator, CancellationToken)`, which runs once after every step completes.

Each `SagaStep<TState>` carries a stable `Key`, a `RunAsync` body that sends a participant command through `ICommandMediator`, and an `After` list of step keys that must complete first. The runner orders steps so every `After` edge holds and keeps registration order between independent steps. In each pass the runner invokes a step only when every step its `After` list names is `Completed`, either from an earlier pass or earlier in the same pass. A repeated key, a missing `After` target, or a cycle fails composition with `DurableStorageConfigurationException`.

A step reports one of four outcomes:

| Outcome | Meaning |
| --- | --- |
| `StepOutcome.Completed` | The step finished. The runner checkpoints it and skips it on every later pass. |
| `StepOutcome.Held(reason, retryAfter)` | The step cannot finish yet. The runner records `Held` and retries after the delay. |
| `StepOutcome.Failed(error, retryAfter)` | The step failed. The runner records `Failed` and retries after the delay. A thrown exception is mapped to `Failed` with a one-hour default delay. |
| `StepOutcome.Faulted(error, reason)` | The step ended the saga with a failure. The runner persists saga status `Faulted` with the reason (falling back to the error message when the reason is null or blank), cancels the scheduled wakeup, records `litebus.saga.faulted`, and stops the pass. Later passes skip the row. |

Progress is persisted as `SagaOrchestration<TState>(State, Steps)` under the orchestrator's saga definition identifier. Each `SagaStepRecord` carries the step key, a `SagaStepStatus` (`Pending`, `Completed`, `Held`, `Failed`, or `Faulted`), a reason, and a completion timestamp. A new instance is created from the trigger business key, and the trigger registers a business-key starter, so trigger messages with different trace ids converge on one row.

## Pass Semantics

`SagaOrchestratorRunner<TState, TTrigger>.RunTriggerAsync(trigger, tenantId, ct)` starts or continues a pass:

1. Load the row by `(SagaDefinitionId, CorrelationKey, tenantId)`, or create it from `CreateInitialState`.
2. Skip the pass when the row is `Completed` or `Faulted`.
3. Run every step whose checkpoint is not `Completed` and whose `After` dependencies are all `Completed`, in ordered sequence, each inside its own `RootMediationScope`. A step whose dependency is not `Completed` is skipped: its checkpoint stays as it was, no command is sent, and it adds no retry delay. Steps without dependencies still run in the same pass.
4. Checkpoint each step that ran through `ISagaStore.SaveAsync`, incrementing the optimistic version.
5. When no open step remains, run `CompleteAsync`, write the final state and the completed status through `SaveAndCompleteAsync`, and cancel the scheduled wakeup.
6. When open steps remain, schedule a `SagaOrchestratorWakeup` after the smallest `retryAfter` among the steps that ran and did not complete, then save the row as `SagaStatus.Held` with the first open step's reason. A scheduling failure leaves the saga in its previous state instead of held with no wakeup that could resume it. A skipped step adds no delay of its own. The default for a step that did not name a delay is one hour.

Passes for one correlation are serialized by an in-process gate that covers trigger and wakeup passes, so two deliveries in one process never run a pass concurrently or invoke completion twice. A pass that loses an optimistic-concurrency race reloads the row and retries, up to 3 attempts. Completion is at-least-once across processes: a cross-process retry may repeat a step whose participant command already ran, so participant commands must be idempotent.

`ResumeAsync(SagaOrchestratorWakeup, tenantId, ct)` runs the same pass for a delivered wakeup. A wakeup that names a missing row is logged at debug level and skipped. A wakeup for a different saga definition throws `ArgumentException`.

The schedule key is `saga-orchestrator:{tenant}:{definition}:{correlation}`. A new pass replaces the pending wakeup for that key rather than stacking wakeups.

## Wiring

`AddOrchestrator` registers the orchestrator instance as supplied and `SagaOrchestratorRunner<TState, TTrigger>` with scoped lifetime (`InstanceLifetime.Scoped`) for injection from the calling dispatch scope, plus the dispatch handlers that drive the runner: one closed `SagaOrchestratorTriggerHandler<TState, TTrigger>` per orchestrator and one shared `SagaOrchestratorWakeupHandler` that routes a delivered `SagaOrchestratorWakeup` through `SagaOrchestratorWakeupRouter` to the runner owning its saga definition id. Each handler registers with the container as scoped, the same lifetime the messaging module gives handlers it discovers, and the application registers the outbox contract of its trigger event. `EnableSaga()` registers the wakeup contract `litebus.saga-orchestrator-wakeup` (`SagaOrchestratorWakeup.ContractName`):

```csharp
saga.AddOrchestrator<WorkspaceErasureOrchestrator, ErasureState, ErasureTrigger>();
```

A trigger delivered by the outbox or published through the event mediator reaches `RunTriggerAsync`, and a delivered wakeup reaches `ResumeAsync`, with the tenant read from the ambient saga correlation of the processed envelope or from the ambient execution identity when the trigger arrives without an envelope. A wakeup whose saga definition id no registered orchestrator owns is ignored.

An orchestrator requires a registered `ISagaStore`, `ICommandMediator`, and `ISagaScheduler`. The saga outbox integration supplies the scheduler. A missing `ISagaScheduler` or `IContractReader` fails composition with a message naming it. A missing `ISagaStore` or `ICommandMediator` fails at runner resolution in the scoped factory, which throws `LiteBusConfigurationException` naming the missing port.

Each framework handler carries a stable subscriber name for per-handler outbox delivery. Each closed trigger handler carries `litebus.saga.<saga definition id>` (for example `litebus.saga.library.close-branch`), registered as the explicit name for that orchestrator's handler type, so two orchestrators triggered by the same event keep distinct names and renaming a CLR type changes no recorded envelope. The shared wakeup handler carries `litebus.saga-orchestrator-wakeup` through `SubscriberNameAttribute`, the same value as the wakeup contract name. Dispatch still accepts the handler full type names recorded before the names were adopted.

## Public Surface

| Surface | Package | Role |
| --- | --- | --- |
| `SagaModuleBuilder.AddOrchestrator<TOrchestrator, TState, TTrigger>()` | `LiteBus.Saga` | Registers one orchestrator and its runner |
| `ISagaOrchestrator<TState, TTrigger>` | `LiteBus.Saga.Abstractions` | Workflow definition contract |
| `SagaStep<TState>` | `LiteBus.Saga.Abstractions` | One ordered participant step with `Key`, `RunAsync`, and `After` |
| `StepOutcome` | `LiteBus.Saga.Abstractions` | `Completed`, `Held`, `Failed`, and `Faulted` step results |
| `SagaOrchestration<TState>` | `LiteBus.Saga.Abstractions` | Persisted state and step checkpoints |
| `SagaStepRecord`, `SagaStepStatus` | `LiteBus.Saga.Abstractions` | One checkpoint and its status |
| `SagaOrchestratorRunner<TState, TTrigger>` | `LiteBus.Saga` | Runs one pass and resumes wakeups |
| `SagaOrchestratorWakeup` | `LiteBus.Saga.Abstractions` | The scheduled wakeup event |

## Packages

- `LiteBus.Saga`
- `LiteBus.Saga.Abstractions`
- `LiteBus.Saga.OutboxIntegration` (scheduler)
- `LiteBus.Commands.Abstractions` (participant commands)

## Requires

- `saga.outbox-integration`, which supplies `ISagaScheduler`.
- A saga storage adapter.
- The command module, which supplies `ICommandMediator`.
- An outbox contract for the trigger event, registered by the application. The wakeup contract comes with `EnableSaga()`.

## Invariants

- Every step runs inside a `RootMediationScope`, so it does not inherit the ambient context of the pass that triggered it.
- A completed step is never run again on a later pass.
- A step runs only when every step its `After` list names is `Completed`. A skipped dependent keeps its checkpoint, sends no command, and adds no retry delay.
- A step that reports `Held` or `Failed` keeps its checkpoint and is retried after the wakeup.
- A step that reports `Faulted` ends the saga as `SagaStatus.Faulted`, cancels the wakeup, and starts no new pass.
- Passes for one correlation are serialized in process by a gate covering trigger and wakeup passes.
- A pass that loses an optimistic-concurrency race reloads the row and retries up to 3 attempts.
- Completion is at-least-once across processes, so every participant command must be idempotent.
- The row is saved as `Held` with the first open step's reason while any step remains open.
- The smallest `retryAfter` among the steps that ran and did not complete sets the wakeup delay. A thrown step uses one hour.
- `CompleteAsync` runs before the final `SaveAndCompleteAsync`, so a completion command failure leaves the row held.
- A completed or faulted row starts no new pass.
- A conflicting orchestrator for one saga definition fails composition and names both sources. An identical repeat is a no-op.
- The trigger message type registers a business-key starter, so the correlation key comes from `CorrelationKey(TTrigger)`.

## Non-Goals

- The orchestrator has no branching, parallel fan-out, or compensation language. Steps are one ordered list.
- The orchestrator does not retry a participant command itself. It records the step outcome and reschedules the pass.

## Observability

The orchestrator runner logs a step fault at warning level and a wakeup for a missing row at debug level, through `ILogger<SagaOrchestratorRunner<TState, TTrigger>>` when a logger is registered. It records `started` once per new orchestration, `step.completed` per completed step, `faulted` through `SagaTelemetry.RecordFaulted` on a terminal `StepOutcome.Faulted` only (not on `StepOutcome.Failed` or on a thrown step exception, which is mapped to `Failed`), `held` once per held pass with the first open step reason, and `completed` once per completed pass, each inside its saga or step span.

Use the following instead:

- Use the `saga.stuck` probe to find rows that stayed `Held` longer than expected.
- Read `SagaInstance<SagaOrchestration<TState>>` through `LoadAsync` to inspect step checkpoints.

## References

- [Architecture](../../architecture/README.md)
- [outbox-integration](outbox-integration.md)
- [testing](testing.md)
- [opentelemetry](opentelemetry.md)

## Test Coverage

### Covered Use Cases

#### `SagaOrchestratorRunnerTests.RunTrigger_WhenAllStepsComplete_CompletesOnceWithSaveAndComplete`

- **Use case**: A pass that completes every step writes the final state and completion in one call.
- **Test kind**: Unit
- **Description**: The test runs a two-step orchestrator through `RunTriggerAsync`.
- **Behavior**: Each step checkpoints, then `CompleteAsync` and `SaveAndCompleteAsync` run.
- **Expected outcome**: The row is completed and the scheduled wakeup is cancelled.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaOrchestratorRunnerTests.RunTrigger_WhenStepHeld_SchedulesWakeupAndResumedPassRunsOnlyHeldStep`

- **Use case**: A held step schedules a wakeup, and the resumed pass runs only the open step.
- **Test kind**: Unit
- **Description**: The first step is held for a delay, then the fake clock advances.
- **Behavior**: The row is saved as `Held` with the step reason, and `ResumeAsync` skips the completed step.
- **Expected outcome**: The second pass completes the workflow.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaOrchestratorRunnerTests.Resume_WhenStepsCompletedBeforeCrash_ResumesAtNextStep`

- **Use case**: A crash after a checkpoint leaves the completed step skipped on resume.
- **Test kind**: Unit
- **Description**: The test simulates a crash after the first step checkpoint.
- **Behavior**: Resume loads the checkpoint and continues at the next step.
- **Expected outcome**: The first step does not run again.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaOrchestratorRunnerTests.RunTrigger_WhenStepsRegisteredOutOfOrder_RunsInAfterOrder`

- **Use case**: The runner orders steps by their `After` edges.
- **Test kind**: Unit
- **Description**: Steps are declared in reverse dependency order.
- **Behavior**: The runner topologically orders them.
- **Expected outcome**: Steps run in dependency order, keeping registration order between independent steps.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaOrchestratorRunnerTests.RunTrigger_WhenStepThrows_RecordsFailedWithDefaultRetryAndSkipsCompletedOnResume`

- **Use case**: A thrown step becomes a `Failed` checkpoint with the default retry delay.
- **Test kind**: Unit
- **Description**: A step throws on the first pass.
- **Behavior**: The runner records `Failed` and schedules a one-hour wakeup.
- **Expected outcome**: The resume retries only the failed step.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaOrchestratorRunnerTests.RunTrigger_WhenSagaAlreadyCompleted_DoesNothing`

- **Use case**: A completed row starts no new pass.
- **Test kind**: Unit
- **Description**: The test runs the trigger against a completed row.
- **Behavior**: The runner returns without sending commands.
- **Expected outcome**: No step runs and no command is sent.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaOrchestratorRunnerTests.AddOrchestrator_WhenAfterFormsCycle_Throws`

- **Use case**: A cyclic or malformed step graph fails composition instead of looping at runtime.
- **Test kind**: Unit
- **Description**: The test registers steps whose `After` edges form a cycle.
- **Behavior**: The builder validates the graph.
- **Expected outcome**: Composition throws `DurableStorageConfigurationException`.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaOrchestratorDispatchTests.TriggerDeliveredByOutbox_WhenProcessed_ShouldRunOrchestratorToCompletion`

- **Use case**: A trigger delivered by the outbox reaches the runner with no application handler.
- **Test kind**: Unit
- **Description**: The test accepts the trigger through the outbox and runs the processor.
- **Behavior**: The framework trigger handler calls `RunTriggerAsync`.
- **Expected outcome**: The orchestration completes.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

#### `SagaOrchestratorDispatchTests.TriggerPublishedThroughEventMediator_WhenNoEnvelopeExists_ShouldReachRunner`

- **Use case**: A trigger published through the event mediator reaches the runner without an envelope.
- **Test kind**: Unit
- **Description**: The test publishes the trigger without durable storage.
- **Behavior**: The handler resolves the tenant from the ambient execution identity.
- **Expected outcome**: The orchestration starts.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

#### `SagaOrchestratorDispatchTests.HeldStep_WhenWakeupDeliveredLater_ShouldResumeFromCheckpoint`

- **Use case**: A held step resumes from its checkpoint when the wakeup delivers.
- **Test kind**: Unit
- **Description**: The first pass holds a step, then the wakeup delivers.
- **Behavior**: The shared wakeup handler routes to the owning runner, which skips completed steps.
- **Expected outcome**: The orchestration completes.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

#### `SagaOrchestratorDispatchTests.TriggerDeliveredByOutbox_WhenTenantsDiffer_ShouldIsolateRowsByTenant`

- **Use case**: Triggers with different tenants converge on separate rows.
- **Test kind**: Unit
- **Description**: The test delivers the same trigger business key under two tenants.
- **Behavior**: Each pass reads the tenant from the processed envelope correlation.
- **Expected outcome**: Two isolated orchestration rows advance independently.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

#### `SagaOrchestratorDispatchTests.WakeupForUnknownDefinition_WhenDelivered_ShouldBeIgnored`

- **Use case**: A wakeup for an unknown saga definition is ignored.
- **Test kind**: Unit
- **Description**: The test delivers a wakeup no orchestrator owns.
- **Behavior**: The router finds no runner type and the handler returns.
- **Expected outcome**: No pass runs and no error surfaces.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/Saga/`.

#### `SagaOrchestratorFaultedAndRetryTests.RunTrigger_WhenStepFaults_ShouldPersistFaultedAndStop`

- **Use case**: A faulted step ends the saga terminally and stops the pass.
- **Test kind**: Unit
- **Description**: A step returns `StepOutcome.Faulted` with a reason.
- **Behavior**: The runner persists `SagaStatus.Faulted`, cancels the wakeup, and records the faulted outcome.
- **Expected outcome**: The row is faulted with the supplied reason, no wakeup remains scheduled, and a resumed pass sends no command.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaOrchestratorFaultedAndRetryTests.RunTrigger_WhenConcurrentForSameCorrelation_ShouldSerializePasses`

- **Use case**: Concurrent triggers for one correlation run one serialized pass.
- **Test kind**: Unit
- **Description**: Two triggers for the same correlation race while the first step is blocked.
- **Behavior**: The in-process correlation gate holds the second pass until the first finishes.
- **Expected outcome**: Each step and completion runs once.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaOrchestratorTelemetryTests` (failed, held, resumed, and completed orchestration)

- **Use case**: The runner emits each counter once with its span across a full lifecycle.
- **Test kind**: Unit
- **Description**: The test runs an orchestrator through failed, held, resumed, and completed passes.
- **Behavior**: A `MeterListener` and `ActivityListener` observe the `LiteBus.Saga` meter and source.
- **Expected outcome**: Each of started, step completed, held, completed, and faulted appears once with its span.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

### Out-of-Scope Use Cases

- Branching, parallel fan-out, and compensation DSL.
- Cron scheduling outside the outbox.
