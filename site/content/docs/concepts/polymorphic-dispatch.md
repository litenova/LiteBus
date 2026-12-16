# Polymorphic Dispatch

Polymorphic dispatch lets one handler process a whole family of related messages by targeting a base type or interface they share. Write an auditing pre-handler once against `IAuditableCommand` and it runs for every command that implements it. This page builds on the handler stages in [The Handler Pipeline](handler-pipeline.md) and pairs with [Open Generic Handlers](open-generic-handlers.md), which solves the related but distinct problem of applying behavior to all messages regardless of shape.

## Shared Handlers for Message Families

Polymorphic dispatch uses C# contravariance (`in` keyword) in handler interfaces. It lets you write shared, cross-cutting logic once and apply it to an entire family of commands, queries, or events.

This feature applies to pipeline handlers, and to main handlers as a fallback. Commands and queries resolve a direct handler first and use an indirect (base-type) handler only when no direct handler survives filtering. Events run direct and indirect main handlers together.

## Base Type, Base Handler, and Mediation

Consider a set of commands that all relate to auditable actions.

### 1. Define a Base Message Type

Define a base class or interface that all related messages implement.

```csharp
// Base interface for all auditable commands
public interface IAuditableCommand : ICommand
{
    Guid CorrelationId { get; }
    string UserId { get; }
}

// Concrete commands that implement the base interface
public sealed class CreateProductCommand : IAuditableCommand, ICommand<Guid>
{
    // ... properties
}

public sealed class DeleteUserCommand : IAuditableCommand, ICommand
{
    // ... properties
}
```

### 2. Create a Handler for the Base Type

Create a single pre-handler that targets the base `IAuditableCommand` interface.

```csharp
// This single pre-handler will run for ANY command implementing IAuditableCommand.
public sealed class AuditingPreHandler : ICommandPreHandler<IAuditableCommand>
{
    private readonly IAuditLogger _auditLogger;

    public AuditingPreHandler(IAuditLogger auditLogger)
    {
        _auditLogger = auditLogger;
    }

    public Task PreHandleAsync(IAuditableCommand command, CancellationToken cancellationToken = default)
    {
        // Log that an auditable action is about to occur.
        _auditLogger.Log(
            $"Audit: Action of type '{command.GetType().Name}' initiated by user '{command.UserId}'."
        );
        return Task.CompletedTask;
    }
}
```

### 3. Mediation

When you send a derived command, LiteBus discovers and runs the handler for the base type.

```csharp
// Sending a CreateProductCommand...
await _commandMediator.SendAsync(new CreateProductCommand { ... });
// ...will trigger AuditingPreHandler.

// Sending a DeleteUserCommand...
await _commandMediator.SendAsync(new DeleteUserCommand { ... });
// ...will also trigger AuditingPreHandler.
```

## Handler Resolution for Base Types

The contravariant type parameter (`in TMessage`) on the handler interfaces enables this behavior:

```csharp
// The 'in' keyword allows a handler for a base type to accept a derived type.
public interface IMessagePreHandler<in TMessage> { ... }
public interface IMessagePostHandler<in TMessage, in TMessageResult> { ... }
```

When LiteBus resolves handlers, its `ActualTypeOrFirstAssignableTypeMessageResolveStrategy` finds handlers for both the concrete message type and any of its base types or implemented interfaces.

### Message Descriptor Resolution Precedence

Every message is mediated through the descriptor of its own runtime type:

1. **Exact registration**: when the runtime message type is registered, its descriptor already links the handlers of every base type and interface it has.
2. **Registration on first dispatch**: when it is not registered, but a registered type covers it (a base class, an interface it implements, or the generic definition it is constructed from), the mediator registers the runtime type the first time the message is sent. The new descriptor links the handlers of every covering type, so a derived command runs both the handler on its base class and the pre-handler on its interface. You do not have to register every concrete message.

A command or query then runs exactly one main handler:

1. **Direct handler**: a handler registered for the message type itself wins.
2. **Generic definition**: otherwise a handler registered for the message's own generic definition, such as `ListQueryHandler<T>` for `ListQuery<string>`.
3. **Most-derived supertype**: otherwise the handler registered for the most-derived base type or interface, scored as base-type chain length plus implemented interface count.
4. **Ambiguity guard**: when handlers registered for two or more different types share the highest score, mediation throws `AmbiguousMessageResolveException` instead of picking arbitrarily. Two handlers registered for the same type throw `MultipleHandlerFoundException`.

The same rules apply whether or not the message was registered at startup, so assembly scanning and explicit handler registration produce the same handler. Events run every applicable handler. Register base-interface handlers against the interface type. LiteBus routes them through the indirect collections described in [The Handler Pipeline](handler-pipeline.md).

## Use Cases

- **Auditing**: A single post-handler for an `IAuditable` interface logs all state-changing operations.
- **Authorization**: A single guard for a `ISecuredOperation` interface checks user permissions for a family of related commands or queries.
- **Validation**: A validator for a base `IPaginatedQuery` checks that pagination parameters (`PageNumber`, `PageSize`) stay within their valid ranges for all queries that support pagination.
- **Tenant Isolation**: A pre-handler for an `ITenantSpecific` interface scopes the request to the correct tenant.

## Usage Conventions

- **Define Clear Base Contracts**: The base message interface or class defines the shared data the polymorphic handler needs.
- **Use for Cross-Cutting Concerns**: Polymorphic dispatch fits logic that applies uniformly across a set of related messages, such as security, logging, or validation.
- **Remember the Scope**: Pipeline handlers registered for a base type run alongside message-specific ones. A base-type main handler covers a command or query that has no direct handler of its own, and joins every broadcast of a matching event.

## Polymorphic Dispatch vs. Open Generic Handlers

Both features let one handler class cover many messages, but they solve fundamentally different problems. The comparison below shows when to use each, or both together.

### Comparison

| Aspect | Polymorphic Dispatch | Open Generic Handlers |
| :--- | :--- | :--- |
| **Mechanism** | C# contravariance (`in TMessage`). A handler for a base type accepts derived types. | Generic type closing. LiteBus calls `MakeGenericType` at startup to create concrete handlers. |
| **Targeting** | A specific base type or interface (e.g., `IAuditableCommand`). | All messages satisfying generic constraints (e.g., `where T : ICommand`). |
| **Message requirements** | Each message must _explicitly_ implement the base interface. | No changes to messages required. Constraints are checked automatically. |
| **Handler receives** | The _base type_ (e.g., `IAuditableCommand`). Can access shared properties directly. | The _concrete type_ (e.g., `CreateProductCommand`). No access to shared properties unless the handler casts or uses reflection. |
| **Scope** | Opt-in: only the subset of messages implementing the interface. | Opt-out: applies to _all_ matching messages by default. |
| **Granularity** | Fine-grained: you control exactly which messages are affected by choosing which implement the interface. | Broad: everything matching the constraint is included unless you add narrower constraints. |
| **DI registration** | Standard: `module.Register<AuditingPreHandler>()`. | Must use open generic syntax: `module.Register(typeof(MyHandler<>))`. |
| **Runtime cost** | Zero extra cost: standard assignability check during handler resolution. | Zero extra cost: closed handlers are cached at startup, identical to hand-written ones. |
| **Best for** | Behavior that _depends on shared data_ from the base interface. | Behavior that applies _universally_ and doesn't need shared properties. |

### When to Use Polymorphic Dispatch

Use polymorphic dispatch when your handler **needs to read or write properties defined on a shared interface**. The handler receives the message typed as the base interface, giving direct access to those shared members.

```csharp
// The handler needs CorrelationId and UserId; polymorphic dispatch is ideal.
public interface IAuditableCommand : ICommand
{
    Guid CorrelationId { get; }
    string UserId { get; }
}

public sealed class AuditingPreHandler : ICommandPreHandler<IAuditableCommand>
{
    public Task PreHandleAsync(IAuditableCommand command, CancellationToken ct)
    {
        // Direct access to shared properties; no casting needed.
        _logger.Log($"User {command.UserId} initiated {command.GetType().Name} (Correlation: {command.CorrelationId})");
        return Task.CompletedTask;
    }
}
```

Good fits include:
- Auditing with `CorrelationId` / `UserId`
- Authorization by reading `ISecuredOperation.RequiredPermission`
- Tenant isolation using `ITenantSpecific.TenantId`
- Pagination validation on `IPaginatedQuery.PageSize`

### When to Use Open Generic Handlers

Use open generic handlers when the behavior **does not depend on the message's shape** and should apply to all (or most) messages of a given type.

```csharp
// The handler only needs the type name; no shared interface needed.
public sealed class CommandLoggingPreHandler<T> : ICommandPreHandler<T>
    where T : ICommand
{
    public Task PreHandleAsync(T message, CancellationToken ct)
    {
        // Works for every command, regardless of its properties.
        _logger.LogInformation("Executing: {Type}", typeof(T).Name);
        return Task.CompletedTask;
    }
}
```

Good fits include:
- Logging / tracing every command or query
- Performance metrics and timing
- Transaction wrapping (`UnitOfWork` commit/rollback)
- FluentValidation integration (resolve `IValidator<T>` from DI)
- Idempotency checks (record/check a command ID)

### Decision Flowchart

Decide in this order:

1. **Does the handler need shared properties from the message?**
   - **Yes**: Use **Polymorphic Dispatch**. Define a base interface with those properties.
   - **No**: Continue to 2.

2. **Should the handler apply to _all_ messages of this module, or only a specific subset?**
   - **All** (or most): Use an **Open Generic Handler** with a broad constraint (e.g., `where T : ICommand`).
   - **A specific subset**: Use an **Open Generic Handler** with a narrow constraint (e.g., `where T : ICommand, IAuditable`) _or_ use **Polymorphic Dispatch** on the subset interface.

3. **Do I want explicit opt-in or automatic opt-in?**
   - **Explicit** (each message must declare participation): Use **Polymorphic Dispatch**.
   - **Automatic** (applies unless constraints exclude it): Use **Open Generic Handler**.

### Using Both Together

The two features complement each other. You can use open generic handlers for universal concerns and polymorphic dispatch for targeted behavior, all on the same message.

```csharp
// --- Universal: applies to ALL commands (open generic) ---
public sealed class CommandLogger<T> : ICommandPreHandler<T> where T : ICommand
{
    public Task PreHandleAsync(T message, CancellationToken ct)
    {
        Console.WriteLine($"[LOG] Executing: {typeof(T).Name}");
        return Task.CompletedTask;
    }
}

// --- Targeted: applies only to auditable commands (polymorphic dispatch) ---
public sealed class AuditTrailWriter : ICommandPostHandler<IAuditableCommand>
{
    public Task PostHandleAsync(IAuditableCommand command, object? result, CancellationToken ct)
    {
        // Uses shared properties from the interface
        _auditStore.Write(command.UserId, command.CorrelationId, command.GetType().Name);
        return Task.CompletedTask;
    }
}

// --- A message that participates in both ---
public sealed class CreateProductCommand : IAuditableCommand, ICommand<Guid>
{
    public Guid CorrelationId { get; init; }
    public string UserId { get; init; }
    public required string Name { get; init; }
}
```

When you send `CreateProductCommand`, the pipeline runs:
```text
1. CommandLogger<CreateProductCommand>   (open generic, universal)
2. CreateProductCommandHandler           (main handler)
3. AuditTrailWriter                      (polymorphic dispatch; reads UserId/CorrelationId)
```

See [Open Generic Handlers](open-generic-handlers.md) for more on open generic handlers.

## Next

Read [Open Generic Handlers](open-generic-handlers.md) for behavior that applies to every message, and [The Handler Pipeline](handler-pipeline.md) for the stages indirect handlers join.
