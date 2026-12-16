# Execution Context

- **ID**: `mediator.execution-context`
- **Name**: Execution context
- **Maturity**: GA
- **Summary**: Shares per-call state across handlers through a scoped dependency or an ambient context scope.
- **Guide**: [Execution context](../../concepts/execution-context.md)

## What It Does

`IExecutionContext` carries mediation-scoped state:
- `CancellationToken`
- `Items` string-keyed data
- `Data` type-keyed store (`IHandleContextData`)
- `Tags`
- `HandledAt`, read once from the messaging `TimeProvider` when the mediation starts
- `Identity`, who the mediation runs for
- `MessageType`, the runtime type of the message being mediated
- `Parent`, the context of the enclosing mediation, or `null` for a root mediation
- `Cause`, the committed fact that caused a root mediation, or `null` for a nested mediation or an application-started root
- `MessageResult`
- `SuppressPostHandlers()`
- `ReleaseIdempotencyClaim()` (extension method on `IExecutionContext`, not a member)

`IExecutionContext` is registered as a scoped dependency, so a handler declares it as a constructor parameter and the dependency appears in the type signature. `AmbientExecutionContext` stores the current context in an `AsyncLocal<IExecutionContext?>` and is the way to reach it from code that runs outside dependency injection. `CreateScope` sets and restores the ambient context for nested mediations and async flows.

Scoped here means per mediation. The mediator opens the ambient scope before it creates the dispatch scope, and there is one dispatch scope per mediation, so resolving the scoped service returns the context of the mediation in flight.

Beside `SuppressPostHandlers()`, a handler can call `ReleaseIdempotencyClaim()` on the injected context. The method is the extension method `IdempotencyExecutionContextExtensions.ReleaseIdempotencyClaim` in `LiteBus.Messaging.Abstractions`, not a member of `IExecutionContext`. It requests that the active idempotency claim for this mediation be released rather than marked applied, even when the mediation ends `Succeeded`, so the unit of work still commits and a retry with the same key runs the handler again. For a store implementing `ISeparatelyCommittedIdempotencyStore` with a unit of work, the release is deferred until after the commit completes, with the same post-commit retry rule as a completion. Calling it when no claim was granted is a safe no-op, and a `null` context throws `ArgumentNullException`. See [Command Idempotency](command-idempotency.md) and [Releasing a Claim on a Transient Success](../../concepts/idempotency.md#releasing-a-claim-on-a-transient-success).

A handler that sends or publishes another message starts a nested mediation whose parent is the handler's own context. Before a nested mediation starts, the mediator evaluates every registered `IMediationNestingRule` against a `MediationNestingContext` carrying the enclosing context and the inner message type; the first denial throws `NestedMediationException` naming both message types. A root mediation, which has no enclosing context, skips rule resolution entirely.

## Public Surface

```csharp
public sealed class ContextAwarePreHandler : ICommandPreHandler<CreateOrderCommand>
{
    public Task PreHandleAsync(CreateOrderCommand message, CancellationToken cancellationToken = default)
    {
        AmbientExecutionContext.Current.Items["tenant"] = "tenant-a";
        return Task.CompletedTask;
    }
}
```

| API | Role |
| --- | --- |
| `IExecutionContext.Items` | Shared per-call state, string-keyed, for a key that comes from outside the process or for a value that is a flag |
| `IExecutionContext.Data` | Type-keyed store for handing a resolved object from one stage to a later one |
| `IExecutionContext.Tags` | Effective routing tags |
| `IExecutionContext.CancellationToken` | Effective cancellation token |
| `IExecutionContext.HandledAt` | The instant the mediation started. One clock reading shared by every stage |
| `IExecutionContext.Identity` | Who the mediation runs for: the calling principal and the tenant |
| `IExecutionContext.MessageType` | The runtime type of the message being mediated, or `null` for a custom context that does not track it |
| `IExecutionContext.Parent` | The enclosing mediation's context, or `null` for a root mediation |
| `IExecutionContext.Cause` | The committed fact that caused this root mediation, carried as data, or `null` for a nested mediation or an application-started root |
| `MediationCause` | The cause record: `CorrelationId`, `CausationId`, and `Source` |
| `MediationCauseSource` | Where the causing fact came from: `Outbox`, `ImmediateDispatch`, `Inbox`, `RecurringSchedule`, `Saga`, or `DomainEvent` |
| `RootMediationScope.Begin()` / `RootMediationScope.RunAsync(Func<Task>, CancellationToken)` | Clears the ambient execution context for library-started work so it runs as a root mediation, and restores the previous context on disposal |
| `CommandMediationSettings.ForTenant` / `QueryMediationSettings.ForTenant` / `EventMediationSettings.ForTenant` | Settings factories that run a mediation in one tenant |
| `IMediationNestingRule.Evaluate` | Allows or denies a nested mediation |
| `MediationNestingContext.Ancestors()` | The enclosing contexts, nearest first |
| `NestedMediationException` | The denial thrown before the inner pipeline starts, carrying outer and inner message types, reason, and code |
| `CommandModuleBuilder.ForbidNestedCommands()` | Registers the rule that denies a command nested under another command with code `commands.nested-command` |
| `MessageModuleBuilder.UseTimeProvider(TimeProvider)` | Pins the clock `HandledAt` is read from, for tests |
| `IExecutionContext.MessageResult` | Result override written by a post-handler |
| `IExecutionContext.SuppressPostHandlers()` | Skips the post-handlers that have not run yet |
| `IdempotencyExecutionContextExtensions.ReleaseIdempotencyClaim(context)` | Requests release of the current mediation idempotency claim on `Succeeded`, preserving the outcome and the unit-of-work commit; safe no-op without a granted claim |
| `Verdict` | Refuses a message from a guard, with a reason and an optional code |
| `Shortcut` / `Shortcut<TResult>` | Answers a message from a shortcut, so the main handler never runs |
| `AmbientExecutionContext.Current` | The current ambient context |
| `AmbientExecutionContext.HasCurrent` | Whether an ambient context is present |
| `AmbientExecutionContext.CreateScope(IExecutionContext)` | Scoped ambient context |
| `AmbientExecutionContext.ResetForTesting()` | Test-only context reset helper |
| `IHandleContextData.Set<T>` / `Get<T>` / `TryGet<T>` / `Contains<T>` / `Remove<T>` | One value per type |
| `IHandleContextData.Set<T>(key, value)` and the keyed reads | Several values of one type, for a mediation that holds more than one |

## Packages

- `LiteBus.Messaging.Abstractions`
- `LiteBus.Messaging`

## Requires

- `mediator.handler-pipeline`
- `mediator.mediation-settings`

## Invariants

- Context is scoped to one mediation call.
- `HandledAt` is read once when the context is created, so every stage of one mediation observes the same instant, and advancing the clock mid-mediation does not move it. A nested mediation creates its own context and reads its own instant.
- `Current` throws `NoExecutionContextException` when accessed outside scope, and so does resolving `IExecutionContext` from the container outside a mediation.
- The dispatch scope is a child of the root provider, not of the ambient request scope, so an application's scoped services in a handler are per mediation and are not the request's instances. An `IExecutionIdentityProvider` that reads a request-scoped holder observes a fresh default, so providers bridge through `IHttpContextAccessor` and claims.
- A root mediation (durable dispatcher, recurring loop, inbox processor, HTTP request) has a `null` parent. A nested mediation inherits the enclosing mediation's identity unless its settings carry an explicit one.
- A boundary-started root carries its cause as data in `Cause` and leaves `Parent` as `null`, so processor delivery and immediate delivery observe identical lineage. Work the library starts runs inside `RootMediationScope`, which clears the ambient context instead of inheriting it. `Parent` is reserved for synchronous nesting inside a handler.
- Nesting rules run only for a nested mediation, before the inner pipeline starts. The first denial throws `NestedMediationException`, so the denied message never reaches a guard, a handler, or the registry.
- `Data` holds one value per type in its unkeyed slot. A keyed entry and the unkeyed entry of the same type are separate slots, and neither clears the other.
- `Items` and the audit scope state are safe for concurrent use by parallel event handlers. Two handlers racing to set one key leave whichever value landed last, and parallel audit writes share one scope state.
- A shortcut that stops a result-returning command or query supplies the result through its answer, not through the context. A refusal supplies no result, and the value a refused caller receives comes from a registered refusal mapper.
- A `MessageResult` write in the void command flow is ignored by the strategy return path.
- `ReleaseIdempotencyClaim()` changes only idempotency settlement. It preserves `MediationOutcome.Succeeded`, so the unit of work commits normally, and it settles nothing when the mediation granted no claim. With a separately committed store and a unit of work, the release runs after the commit with retries, and a failed commit still releases the deferred claim before the commit exception propagates.
- The companion declaration predicate, `KeyedIdempotencyDeclaration.ReleaseClaimWhen<TResult>`, decides the same release from the mediation result at settlement time; see [Command Idempotency](command-idempotency.md).

## Non-Goals

- Cross-request ambient data persistence.
- Distributed context propagation across processes.
- Replacing explicit message fields for business data.

## Observability

No context-specific meter or trace source is emitted.

Operational alternatives:
- Use `Items` to carry timing markers and emit logs in handlers.
- Validate context isolation with unit tests.

## Test Coverage

### Covered

| Test method | Project |
| --- | --- |
| `CreateScope_dispose_and_ResetForTesting_should_restore_and_clear_context` | `LiteBus.Mediator.UnitTests` |
| `Send_Command_ShouldPropagateContextItemsToAllHandlers` | `LiteBus.Mediator.UnitTests` |
| `mediating_event_with_items_in_settings_propagates_context_correctly` | `LiteBus.Mediator.UnitTests` |
| `Send_TwoCommandsSequentially_OverrideDoesNotLeakBetweenCalls` | `LiteBus.Mediator.UnitTests` |
| `Send_Command_ShouldRetainAmbientScopeUntilHandlerContinuationCompletes` | `LiteBus.Mediator.UnitTests` |
| `HandledAt_is_read_once_when_the_mediation_starts` | `LiteBus.Mediator.UnitTests` |
| `Nested_mediation_reads_its_own_instant` | `LiteBus.Mediator.UnitTests` |
| `Each_mediation_reads_a_fresh_instant` | `LiteBus.Mediator.UnitTests` |
| `ReleaseIdempotencyClaim_commits_unit_of_work_and_releases_claim_so_retry_runs_again` | `LiteBus.Mediator.UnitTests` |
| `ReleaseIdempotencyClaim_without_active_claim_is_a_safe_noop` | `LiteBus.Mediator.UnitTests` |
| `SeparatelyCommittedStore_with_unit_of_work_commits_before_releasing_and_retries_transient_release_failure` | `LiteBus.Mediator.UnitTests` |
| `SeparatelyCommittedStore_releases_deferred_release_claim_when_commit_throws` | `LiteBus.Mediator.UnitTests` |
| `CommandBatch_with_separately_committed_store_commits_then_retries_post_commit_release` | `LiteBus.Mediator.UnitTests` |

### Untested

- High-concurrency nested scopes across large fan-out event handlers.
- Very large `Items` payload memory pressure.

### Out-of-Scope

- Async local diagnostics outside LiteBus mediation.
- External tracing propagation protocol implementation.

## References

- [Execution context](../../concepts/execution-context.md)
- [The handler pipeline](../../concepts/handler-pipeline.md)
