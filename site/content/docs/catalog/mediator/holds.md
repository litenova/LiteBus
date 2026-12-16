# Holds

- **ID**: `mediator.holds`
- **Name**: Holds
- **Maturity**: GA
- **Summary**: Declares named concurrency gates a mediation acquires before its handler runs and releases after the unit of work finishes.
- **Guide**: [Holds](../../concepts/holds.md)

## What It Does

A hold is a named concurrency gate declared on a message. `MessageModuleBuilder.UseHolds()` registers a hold pre-handler that runs at `HandlerPriorities.HoldAcquire`, after validation, authorization, idempotency, audit setup, and timestamp stamping, and before the main handler reads state. The pre-handler reads the `HoldDeclaration` from message metadata for the runtime message type, orders the keys canonically, and acquires them through one `IHoldProvider.AcquireAsync` call. A release completion handler at `HandlerPriorities.HoldRelease` disposes the acquired lease strictly after the unit of work finished, so no competing mediation reads the state the holder changed until the holder's transaction has committed or rolled back.

A timeout raises `HoldConflictException`, and the registered refusal classifier ends the mediation as a conflict refusal carrying the declaration's conflict code, `litebus.hold.conflict` by default. A message that declares holds with no `IHoldProvider` registered is a configuration fault, not a refusal: it ends the mediation as a `MessageFaultException` with code `holds.provider.missing`.

`UseHolds()` registers three things once, as an open generic pre-handler, a release completion handler, and the in-process `InProcessHoldProvider` as the default `IHoldProvider`. The call is idempotent. It also maps the default conflict code to a retryable conflict refusal. A declaration with a custom conflict code needs its own refusal mapping to the conflict kind.

## Public Surface

```csharp
public sealed class PlaceOrderHoldDefinition : IHoldDefinition<PlaceOrderCommand>
{
    public HoldDeclaration Hold =>
        HoldDeclaration.Exclusive<PlaceOrderCommand>(command => command.OrderId);
}

registry.AddMessaging(messaging => messaging.UseHolds());
```

| API | Role |
| --- | --- |
| `MessageModuleBuilder.UseHolds()` | Registers the hold pre-handler at `HandlerPriorities.HoldAcquire`, the release completion handler at `HandlerPriorities.HoldRelease`, the default in-process provider, and the default conflict refusal mapping |
| `IHoldDefinition<TMessage>` | Definition contract that declares the holds for a message through `HoldDeclaration` |
| `HoldDeclaration` | The declared holds: `None()`, `Shared<TMessage>(key, patience, conflictRefusalCode)`, `Exclusive<TMessage>(key, patience, conflictRefusalCode)`, or `Multiple<TMessage>(keys, patience, conflictRefusalCode)` |
| `HoldDeclaration.DefaultPatience` | Default acquisition patience, five seconds. Must be positive |
| `HoldDeclaration.DefaultConflictRefusalCode` | Default conflict code `litebus.hold.conflict` |
| `IHoldProvider.AcquireAsync(HoldAcquireRequest, CancellationToken)` | The provider port. Returns a handle that releases every acquired hold on disposal |
| `HoldAcquireRequest` | The keys, patience, and conflict refusal code passed to the provider in one call |
| `HoldKey` / `HoldMode` | One named hold key and its mode, `Shared` or `Exclusive` |
| `InProcessHoldProvider` | Default provider. Guards each key with an in-process reader-writer gate in one process |
| `HoldConflictException` | Raised inside the stage on a patience timeout, then classified as a conflict refusal |

## Packages

- `LiteBus.Messaging.Abstractions` (declaration, provider port, request, key, mode, and definition contracts)
- `LiteBus.Messaging` (`UseHolds`, pre-handler, release completion handler, `InProcessHoldProvider`, refusal classifier)

## Requires

- `mediator.handler-pipeline`
- `mediator.message-definitions`
- `mediator.handler-priority` (acquire at `HoldAcquire`, release at `HoldRelease`)

## Invariants

- Keys are deduplicated and sorted ordinally by key before acquisition, so two mediations that share keys always acquire them in the same order and cannot deadlock waiting on each other.
- A message with no declaration, an explicit `None`, a declaration exemption covering holds, or a selector that computes an empty key list acquires nothing. None of those cases is an error.
- Release runs strictly after the unit of work finished. A hold spans the handler body and the commit boundary.
- A patience timeout ends the mediation as a conflict refusal carrying the declaration's code. It never escapes as an unhandled exception.
- A message that declares holds with no provider registered ends as `MessageFaultException` with code `holds.provider.missing`.
- `UseHolds()` is idempotent. A second call on the same builder registers nothing twice.
- An application provider replaces the default by registering its own `IHoldProvider` over it. The composition model reports which implementation is in effect.

## Non-Goals

- Cross-process coordination in the default provider. `InProcessHoldProvider` coordinates work inside one process only. Cross-replica coordination uses a storage provider such as the PostgreSQL hold provider.
- Fairness between waiting exclusive holders under continuous shared load in the in-process provider. An exclusive waiter can wait until its patience expires.

## Observability

No hold-specific meter or activity source. A timeout is visible as a conflict refusal through the mediation decision counter, tagged with the deciding stage.

## Test Coverage

### Covered

| Test method | Project |
| --- | --- |
| `The_hold_priorities_fix_acquisition_before_the_handler_and_release_after_the_unit_of_work` | `LiteBus.Mediator.UnitTests` |
| `The_default_conflict_code_carries_the_stable_value` | `LiteBus.Mediator.UnitTests` |
| `An_exclusive_hold_denies_a_competing_mediation_while_the_first_handler_runs` | `LiteBus.Mediator.UnitTests` |
| `A_mediation_after_release_acquires_the_same_hold` | `LiteBus.Mediator.UnitTests` |
| `Shared_holds_overlap_while_both_handlers_run` | `LiteBus.Mediator.UnitTests` |
| `A_timeout_carries_the_declaration_custom_conflict_code` | `LiteBus.Mediator.UnitTests` |
| `Multi_key_acquisition_reaches_the_provider_in_canonical_order` | `LiteBus.Mediator.UnitTests` |
| `A_hold_releases_after_the_handler_fails` | `LiteBus.Mediator.UnitTests` |
| `A_message_declaring_no_holds_never_touches_the_provider` | `LiteBus.Mediator.UnitTests` |
| `Repeating_the_holds_registration_keeps_one_working_composition` | `LiteBus.Mediator.UnitTests` |
| `AcquireAsync_WhenSharedHoldersOverlap_ShouldBothSucceed` | `LiteBus.Storage.Testing` |
| `AcquireAsync_WhenExclusiveHeld_ShouldBlockSharedUntilReleased` | `LiteBus.Storage.Testing` |
| `AcquireAsync_WhenSharedHeld_ShouldBlockExclusiveUntilReleased` | `LiteBus.Storage.Testing` |
| `AcquireAsync_WhenMultiKeyOrdersDiffer_ShouldConflictInsteadOfDeadlocking` | `LiteBus.Storage.Testing` |
| `AcquireAsync_WhenCallerCancels_ShouldPropagateCancellation` | `LiteBus.Storage.Testing` |

### Untested

- Cross-replica contention against a real database for the storage hold provider. The provider contract tests cover the port behavior.

### Out-of-Scope

- Distributed deadlock detection across processes.

## References

- [Holds](../../concepts/holds.md)
- [Handler priority](handler-priority.md)
- [Message definitions](message-definitions.md)
