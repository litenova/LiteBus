# Generic Messages and Handlers

- **ID**: `mediator.generic-messages`
- **Name**: Generic messages and handlers
- **Maturity**: GA
- **Summary**: Supports generic command, query, and event message shapes with closed handlers resolved per concrete type.
- **Guide**: [Generic messages and handlers](../../concepts/generic-messages-and-handlers.md)

## What It Does

LiteBus supports generic message contracts such as `CreateEntityCommand<TEntity, TKey>` and matching closed handlers. The registry stores exact descriptors for closed message types, so handlers for `GetByIdQuery<Order>` and `GetByIdQuery<Customer>` remain independent. When no exact closed descriptor exists, open constructed handler shapes use a generic-definition descriptor as a fallback.

A closed generic message type resolves through its exact closed descriptor. When no exact closed descriptor exists, an open constructed handler shape falls back to a generic-definition descriptor.

## Public Surface

```csharp
public sealed record GetByIdQuery<TEntity>(Guid Id) : IQuery<TEntity>;

public sealed class GetByIdQueryHandler<TEntity> : IQueryHandler<GetByIdQuery<TEntity>, TEntity>
    where TEntity : class, new()
{
    public Task<TEntity> HandleAsync(GetByIdQuery<TEntity> query, CancellationToken cancellationToken = default)
        => Task.FromResult(new TEntity());
}
```

| API | Role |
| --- | --- |
| `ICommand<TResult>` with generic message type | Generic command contract |
| `IQuery<TResult>` / `IStreamQuery<TResult>` with generic message type | Generic query contract |
| `IEvent` or typed plain event with generic payload | Generic event contract |
| `RegisterFromAssembly(...)` on semantic builders | Registers the generic messages and handlers discovered in the assembly |
| `IMessageReader.Find(Type)` | Resolves an exact closed descriptor before an open generic-definition fallback |

## Packages

- `LiteBus.Commands` / `LiteBus.Commands.Abstractions`
- `LiteBus.Queries` / `LiteBus.Queries.Abstractions`
- `LiteBus.Events` / `LiteBus.Events.Abstractions`
- `LiteBus.Messaging`

## Requires

- `mediator.module-registration`
- `mediator.polymorphic-dispatch`

## Invariants

- Generic message handlers must still satisfy the single-handler rule for commands and queries.
- Generic constraints control valid concrete message-handler combinations.
- A handler for a generic message is closed by matching the message type it handles against the runtime message, its base types, and its interfaces. Its type parameters may be nested, reordered, or in the result type. A handler whose shape or constraints do not fit a message is left out of that message's pipeline.
- Closed generic handler registrations never share a direct message descriptor.
- Open generic definitions serve as fallback templates for compatible closed messages.

## Non-Goals

- Auto-generation of generic CRUD message families.
- Schema registry for generic type evolution.
- Durable open generic contract registration without closed type selection.

## Observability

No dedicated telemetry for generic message closing or dispatch is exposed.

Operational alternatives:
- Use handler-level logs with concrete `typeof(T)` metadata.
- Validate coverage through integration and unit tests for representative closed types.

## Test Coverage

### Covered

| Test method | Project |
| --- | --- |
| `Send_LogActivityCommand_ShouldGoThroughHandlersCorrectly` | `LiteBus.Mediator.UnitTests` |
| `Mediating_GetProductByCriteriaQuery_ShouldGoThroughHandlersCorrectly` | `LiteBus.Mediator.UnitTests` |
| `mediating_generic_event_goes_through_registered_handlers_correctly` | `LiteBus.Mediator.UnitTests` |
| `Mediating_StreamQuery_WithIndirectHandler_ShouldUseBaseTypeHandler` | `LiteBus.Mediator.UnitTests` |
| `Register_ClosedGenericHandlers_ShouldKeepIndependentDescriptors` | `LiteBus.Mediator.UnitTests` |
| `GenericMessageHandlerClosingTests` (11 tests: nested result, two type parameters, reordered parameters, nested message argument, constraint selection, stream query, pre, post, completion, and error handlers, generic event interface, ambiguous and unbindable handlers) | `LiteBus.Mediator.UnitTests` |
| `OpenGenericHandlersOnGenericMessagesTests` (open generic guard and pre-handler on generic commands, idempotency for a closed generic command, closed handler overriding the open one) | `LiteBus.Mediator.UnitTests` |
| `DefinitionRegistrationOrderTests` (a definition for a closed generic or derived command, in either registration order) | `LiteBus.Mediator.UnitTests` |
| `AutofacDispatchTimeClosureTests` | `LiteBus.Runtime.UnitTests` |
| Generic message dispatch scenario from the packed packages | `smoke/LiteBus.ConsumerSmoke` |

### Untested

- Generic event publish with high parallel handler counts and aggregate failures.

### Out-of-Scope

- Durable contract migration strategy for many closed generic message variants.
- Compile-time code generation for generic mediator contracts.

## References

- [Generic messages and handlers](../../concepts/generic-messages-and-handlers.md)
- [Open generic handlers](../../concepts/open-generic-handlers.md)
