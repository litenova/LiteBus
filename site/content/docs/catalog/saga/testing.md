# Saga Testing Host

- **ID**: `saga.testing`
- **Name**: Saga Testing Host
- **Maturity**: Extension
- **Summary**: An in-memory host that runs a real saga step orchestrator against a controllable clock so holds, wakeups, and crash recovery are deterministic.

## What It Does

`SagaOrchestratorTestHost<TState, TTrigger>` wires an in-memory saga store, an in-memory wakeup scheduler, and a recording command mediator around the real `SagaOrchestratorRunner<TState, TTrigger>`. No broker, database, or real wait is involved. `ManualTimeProvider` moves the clock, so a seven-day hold is tested in one call.

The host exposes the runner's collaborators so a test can assert outcomes rather than internals:

- `Store` holds the orchestration rows.
- `Scheduler` holds the pending wakeups.
- `Commands` records every participant command a step or completion sent.
- `Clock` is the controllable `ManualTimeProvider`.
- `PendingWakeups` returns the wakeups waiting for their due time, ordered by due time.
- `SentCommands` returns the recorded commands since construction, in send order.
- `SagaDefinitionId` is the definition the host runs.

`StartAsync(trigger, tenantId)` starts a new orchestration or resumes an existing one. `ResumeAsync(correlationKey, tenantId)` resumes one instance from its last checkpoint. `AdvanceAsync(delay, tenantId)` moves the clock and resumes every wakeup that falls inside the window, including wakeups scheduled inside the same window, so a chain of immediately due retries settles in one call. A chain that never settles fails after 100 passes instead of looping without bound.

`CrashAfterStep(key)` arms a one-shot crash. The next pass checkpoints the named step, then stops without the pass status write or wakeup schedule, which mirrors a process kill after the last checkpoint. The arm is consumed once, so a later `ResumeAsync` runs to completion. Arming an unknown step key throws `ArgumentException`, so a misspelled key cannot silently never crash.

`LoadAsync(correlationKey, tenantId)` returns the persisted `SagaInstance<SagaOrchestration<TState>>` or `null`.

## Example

The snippet assumes `using FluentAssertions;` and an `orchestrator` test double in scope:

```csharp
var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
var host = new SagaOrchestratorTestHost<ErasureState, ErasureTrigger>(orchestrator, clock);

await host.StartAsync(new ErasureTrigger { WorkspaceId = "ws-7day" }).ConfigureAwait(false);

var held = await host.LoadAsync("ws-7day").ConfigureAwait(false);
held!.Status.Should().Be(SagaStatus.Held);

await host.AdvanceAsync(TimeSpan.FromDays(7)).ConfigureAwait(false);

var completed = await host.LoadAsync("ws-7day").ConfigureAwait(false);
completed!.Status.Should().Be(SagaStatus.Completed);
```

## Public Surface

| Surface | Package | Role |
| --- | --- | --- |
| `SagaOrchestratorTestHost<TState, TTrigger>` | `LiteBus.Testing.DurableMessaging` | In-memory orchestrator host with a fake clock |
| `StartAsync(...)`, `ResumeAsync(...)` | `LiteBus.Testing.DurableMessaging` | Start or resume one pass |
| `AdvanceAsync(...)` | `LiteBus.Testing.DurableMessaging` | Move the clock and resume due wakeups |
| `CrashAfterStep(key)` | `LiteBus.Testing.DurableMessaging` | Arm a one-shot crash after one step checkpoint |
| `LoadAsync(...)` | `LiteBus.Testing.DurableMessaging` | Read the persisted orchestration |
| `Store`, `Scheduler`, `Commands`, `Clock` | `LiteBus.Testing.DurableMessaging` | The real in-memory collaborators and the controllable clock |
| `PendingWakeups`, `SentCommands` | `LiteBus.Testing.DurableMessaging` | Snapshots of pending wakeups and recorded commands |
| `ManualTimeProvider` | `LiteBus.Testing` | The controllable clock |

## Packages

- `LiteBus.Testing.DurableMessaging`
- `LiteBus.Testing` (transitive, which supplies `ManualTimeProvider`)

## Requires

- `saga.orchestrator`, whose runner the host wraps.
- An `ISagaOrchestrator<TState, TTrigger>` test double or a real orchestrator with scripted step outcomes.

## Invariants

- The host runs the real `SagaOrchestratorRunner`, not a stub, so step ordering and checkpointing follow production behavior.
- `AdvanceAsync` resumes every wakeup due inside the advanced window and fails after 100 chained passes.
- `CrashAfterStep` consumes its arm once. The crash stops the pass before the status write and wakeup schedule.
- A blank correlation key throws `ArgumentException` on `StartAsync`, `ResumeAsync`, and `LoadAsync`.
- A negative delay throws `ArgumentOutOfRangeException` on `AdvanceAsync`.

## Non-Goals

- The host does not test real broker, database, or transport behavior. Use the store or transport integration suites for those.
- The host does not register handlers. It drives the runner directly.
- The host does not simulate clock skew or process restart beyond the one-shot step crash.

## Observability

The host has no observability of its own. It is a test utility.

Use the assertions instead:

- Assert `PendingWakeups` to prove a hold scheduled the expected retry delay.
- Assert `SentCommands` to prove which participant commands a pass sent.
- Assert `LoadAsync().Status` and step checkpoints to prove crash recovery.

## References

- [orchestrator](orchestrator.md)
- [store](store.md)
- [Testing](../../testing/integration-tests.md)

## Test Coverage

The host is proven by its own tests in `tests/LiteBus.Outbox.UnitTests/SagaOrchestratorTestHostTests.cs`.

### Covered Use Cases

#### `SagaOrchestratorTestHostTests.HoldSevenDays_AdvanceCompletesWithoutRealWaits`

- **Use case**: A seven-day hold completes after advancing the fake clock by seven days, with no real wait.
- **Test kind**: Unit
- **Description**: The orchestrator holds a step for seven days. The test advances six days, then one more.
- **Behavior**: The row stays `Held` after six days and completes after the seventh.
- **Expected outcome**: The wakeup is due only after the full delay, and the workflow completes on the final advance.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/`.

#### `SagaOrchestratorTestHostTests.CrashAfterStep_ResumesSkippingCompletedSteps`

- **Use case**: A crash after a checkpoint leaves the completed step skipped on resume.
- **Test kind**: Unit
- **Description**: The test arms `CrashAfterStep` for the first step and then resumes.
- **Behavior**: The crash stops the pass before the status write. Resume loads the checkpoint.
- **Expected outcome**: The first step does not run again and the workflow completes.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/`.

#### `SagaOrchestratorTestHostTests.Start_WhenCorrelationKeyIsBlank_Throws`

- **Use case**: A blank correlation key cannot identify an instance.
- **Test kind**: Unit
- **Description**: The test calls `StartAsync` with a blank business key.
- **Behavior**: The runner validates the key.
- **Expected outcome**: The call throws `ArgumentException`.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/`.

#### `SagaOrchestratorTestHostTests.Advance_WhenDelayIsNegative_Throws`

- **Use case**: A negative advance is rejected.
- **Test kind**: Unit
- **Description**: The test calls `AdvanceAsync` with a negative delay.
- **Behavior**: The host validates the delay before moving the clock.
- **Expected outcome**: The call throws `ArgumentOutOfRangeException`.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/`.

#### `SagaOrchestratorTestHostTests.CrashAfterStep_WhenKeyIsUnknown_Throws`

- **Use case**: Arming a crash for a step that does not exist fails instead of never firing.
- **Test kind**: Unit
- **Description**: The test arms `CrashAfterStep` with an unknown key.
- **Behavior**: The host checks the orchestrator's step keys.
- **Expected outcome**: The call throws `ArgumentException`.
- **Remarks**: `tests/LiteBus.Outbox.UnitTests/`.

### Out-of-Scope Use Cases

- Real broker, database, or transport behavior.
- Handler registration and dispatch.
- Clock skew and multi-process restart.
