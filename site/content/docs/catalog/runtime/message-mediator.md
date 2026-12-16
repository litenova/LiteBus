# Core Message Mediator

- **ID**: `runtime.message-mediator`
- **Name**: Core message mediator
- **Maturity**: GA
- **Summary**: The mediator resolves message descriptors and executes mediation strategies within per-call execution and dispatch scopes.

## What It Does

`MessageMediator` powers semantic mediators. For each call it:

1. Creates the execution context and the dispatch scope.
2. Resolves the message descriptors.
3. Optionally registers plain messages on the spot.
4. Runs the strategy.
5. Retains a mediator-owned scope until async work completes. A caller-supplied `DispatchScope` is never retained or disposed by the mediator.

## Public Surface

| API | Role |
| --- | --- |
| `IMessageMediator.Mediate<TMessage,TResult>(...)` | Main mediation entry |
| `MessageMediationRequest<TMessage,TResult>` | Carries all nine members: resolve strategy, mediation strategy, tags, handler predicate, items, identity, cause, dispatch scope, and on-spot registration |
| `MessageMediationRequest.Identity` | Who the mediation runs for. Request identity wins, then the enclosing mediation identity, then the registered `IExecutionIdentityProvider` |
| `MessageMediationRequest.Cause` | Committed fact that caused a boundary-started root mediation. A set cause starts a root mediation that never inherits the ambient context |
| `MessageMediationRequest.DispatchScope` | Caller-owned dispatch scope. The mediator resolves from it, never disposes it, and applies no scope retention |

## Packages

- `LiteBus.Messaging`
- `LiteBus.Messaging.Abstractions`

## Requires

- `runtime.message-registry`
- `runtime.message-resolution`
- `runtime.mediation-strategies`
- `runtime.dispatch-scopes`

## Invariants

- Each mediation call creates one dispatch scope unless the request supplies `DispatchScope`, in which case the mediator resolves from that scope, never disposes it, and applies no scope retention. The caller owns disposal, as in a command batch where one caller-owned scope serves the whole batch.
- `Mediate` is synchronous and returns the strategy result directly. Scope retention keeps a mediator-owned dispatch scope alive until an async result completes.
- When the descriptor is still missing after the retry path, mediation throws `MessageDescriptorNotFoundException`.
- When no handler exists and on-spot registration is disabled, mediation throws `NoHandlerFoundException`.

## Non-Goals

- Mediating across processes.

## Observability

The mediator exposes no meter in the runtime core.

## Test Coverage

### Covered Use Cases

#### `MessageMediatorTests.Mediate_WhenDescriptorCannotBeResolvedAfterOnTheSpotRegistration_ShouldThrowMessageDescriptorNotFoundException`
- **Test kind**: Unit
- **Expected outcome**: the unresolved descriptor path throws the expected exception

#### `MediationScopeRetentionTests.Mediate_delayed_task_retains_dispatch_scope_until_task_completes`
- **Test kind**: Unit
- **Expected outcome**: the scope remains alive until async completion

### Untested Use Cases

| Use case | Priority | Notes |
| --- | --- | --- |
| Sustained throughput with aggressive on-spot plain message registration | Medium | Functional paths are covered |

### Out-of-Scope Use Cases

- Falling back to a transport automatically when no handler exists.
