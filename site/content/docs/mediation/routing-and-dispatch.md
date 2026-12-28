# Routing, Filtering, and Generic Handlers

Routing selects which handlers run for a message through tags, predicates, base types, and generic handlers. You tag handlers at registration and select tags per call, or you target a shared base type or close one generic handler over many messages.

Prerequisites: [The Handler Pipeline](pipeline.md) and [Commands](commands.md).

## Why and When to Use

One command often needs different pipeline behavior in different contexts. A public API endpoint needs strict input checks on `PlaceOrder`, while an internal batch job sends the same command without that pre-handler. Routing gives you that selection per call without registering a second command or branching inside the handler.

Use tags when the context is static and known at the call site. Use a predicate when the selection depends on runtime facts about the handler itself. Use a base-type handler when the behavior needs properties from a shared interface, such as an actor id or a correlation id. Use an open generic handler when the behavior applies to every matching message and needs nothing from the message shape. Use a generic message when the operations themselves are uniform across entity types.

Do not use any of these mechanisms to hide a missing design decision. A tag is not a permission, a generic handler is not a domain concept, and a base interface is not a substitute for naming the family of messages it collects.

## Select Handlers by Tag

Apply `[HandlerTag]` or `[HandlerTags]` to pipeline handlers that belong to a named context. Untagged handlers run in every context. Define tag names as constants so a typo fails at compile time and the analyzer can match the call site:

```csharp
public static class OrderTags
{
    public const string PublicApi = "PublicAPI";
    public const string AdminApi = "AdminAPI";
}

[HandlerTag(OrderTags.PublicApi)]
public sealed class StrictCheckoutPreHandler : ICommandPreHandler<PlaceOrder>
{
    private readonly ILogger<StrictCheckoutPreHandler> _logger;

    public StrictCheckoutPreHandler(ILogger<StrictCheckoutPreHandler> logger) => _logger = logger;

    public Task PreHandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Strict checkout checks for customer {CustomerId} and total {TotalAmount}",
            command.CustomerId,
            command.TotalAmount);
        return Task.CompletedTask;
    }
}

public sealed class OrderAuditPreHandler : ICommandPreHandler<PlaceOrder>
{
    private readonly ILogger<OrderAuditPreHandler> _logger;

    public OrderAuditPreHandler(ILogger<OrderAuditPreHandler> logger) => _logger = logger;

    public Task PreHandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Audit entry for order from customer {CustomerId}", command.CustomerId);
        return Task.CompletedTask;
    }
}
```

Pass active tags when you mediate. One tag uses the sugar overload, and several tags go through the routing settings on the mediation settings type:

```csharp
await commandMediator.SendAsync(command, OrderTags.PublicApi, cancellationToken).ConfigureAwait(false);

var settings = new CommandMediationSettings
{
    Routing = new CommandRoutingSettings
    {
        Tags = [OrderTags.AdminApi, "HighPriority"]
    }
};

await commandMediator.SendAsync(command, settings, cancellationToken).ConfigureAwait(false);
```

Queries and events use the same pattern with `QueryMediationSettings` and `QueryRoutingSettings`, or `EventMediationSettings` and `EventRoutingSettings`.

Tag selection follows three rules:

1. Untagged handlers always run, because they belong to every context.
2. Tagged handlers run when at least one of their tags matches a tag passed for the call.
3. Handlers whose tags match none of the passed tags are skipped for that call.

Analyzer LB1011 (Orphan Handler Tag) warns when no mediation call in the compilation references a `[HandlerTag]` value. A tag that nothing selects is dead registration, and the warning names it at build time. See [Roslyn Analyzers](../reference/analyzers.md).

### When Not to Use Tags

Do not use tags as authorization. Filtering removes a handler from the candidate set before the pipeline runs, so a tagged-out guard is not a denial and leaves no record a security review can read. Per-caller permission belongs in a guard or an authorization declaration (see [Authorization](../policies/authorization.md)), and the decision should report `Denied` with a reason.

Do not assign a separate tag to each business action to avoid naming separate handlers. If `PlaceOrder`, `CancelOrder`, and `PayOrder` each need different behavior, register different handlers for different messages. Tags select contexts such as public API, internal service, or reporting, not individual commands.

## Select Handlers with a Predicate

A predicate receives the descriptor for each candidate handler and returns whether that handler runs. Filtering applies tags first, then the predicate refines the tagged candidate set:

```csharp
public interface IHighValueOrderHandler
{
}

public sealed class ShipmentNotificationHandler : IEventHandler<OrderShipped>, IHighValueOrderHandler
{
    private readonly IShipmentNotifier _notifier;

    public ShipmentNotificationHandler(IShipmentNotifier notifier) => _notifier = notifier;

    public Task HandleAsync(OrderShipped @event, CancellationToken cancellationToken = default) =>
        _notifier.SendTrackingEmailAsync(@event.OrderId, @event.TrackingNumber, cancellationToken);
}

var settings = new EventMediationSettings
{
    Routing = new EventRoutingSettings
    {
        HandlerPredicate = descriptor =>
            descriptor.HandlerType.IsAssignableTo(typeof(IHighValueOrderHandler))
    }
};

await eventMediator.PublishAsync(orderShipped, settings, cancellationToken).ConfigureAwait(false);
```

Commands and queries take `Func<IHandlerDescriptor, bool>` in their routing settings. Event routing takes the named `EventHandlerFilter` delegate, which has the same shape. Name the delegate type when you store a predicate in a field or combine predicates with logical operators.

`IHandlerDescriptor` carries the facts a predicate can inspect:

| Property | Meaning |
| --- | --- |
| `HandlerType` | The handler class type |
| `MessageType` | The message type it handles |
| `Priority` | The handler priority value |
| `Tags` | The tags applied to the handler |
| `RegistrationSequence` | Registration order; lower values registered earlier |
| `ContractType` | The closed contract dispatch discovered for this handler |

Use a predicate for runtime decisions a static tag cannot express, such as a marker interface, a feature flag resolved at the call site, or a namespace boundary between modules. Prefer tags for stable contexts, because a reviewer can read every tag value in one search.

## Run One Handler for a Message Family

Polymorphic dispatch lets a handler target a base class or interface that several messages implement. The handler receives the message typed as the base type, so it reads shared properties directly with no cast. Handler interfaces declare the message type parameter as contravariant (`in TMessage`), and the resolve strategy finds handlers for the runtime type and for every base type and interface it covers.

Define the shared contract on the messages that participate, then write one handler against it:

```csharp
public interface IAuditableOrderCommand : ICommand
{
    Guid CorrelationId { get; }
    string ActorId { get; }
}

public sealed record PlaceOrderCommand(Guid CustomerId, decimal TotalAmount) : IAuditableOrderCommand, ICommand<Guid>
{
    public Guid CorrelationId { get; init; }
    public string ActorId { get; init; } = string.Empty;
}

public sealed record CancelOrderCommand(Guid OrderId) : IAuditableOrderCommand, ICommand
{
    public Guid CorrelationId { get; init; }
    public string ActorId { get; init; } = string.Empty;
}

public sealed class OrderAuditPreHandler : ICommandPreHandler<IAuditableOrderCommand>
{
    private readonly ILogger<OrderAuditPreHandler> _logger;

    public OrderAuditPreHandler(ILogger<OrderAuditPreHandler> logger) => _logger = logger;

    public Task PreHandleAsync(IAuditableOrderCommand command, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Auditable command {CommandType} by {ActorId} correlation {CorrelationId}",
            command.GetType().Name,
            command.ActorId,
            command.CorrelationId);
        return Task.CompletedTask;
    }
}
```

Register the pre-handler as an ordinary pipeline handler. A derived command that was never registered at startup registers on first dispatch when a registered base type or interface covers it, and its descriptor then links the handlers of every covering type. You do not need to register every concrete message.

Main handler precedence for commands and queries is fixed:

1. A handler registered for the message type itself wins.
2. Otherwise, a handler registered for the message generic definition wins.
3. Otherwise, the handler registered for the most-derived base type or interface wins, scored by base-type chain length plus implemented interface count.
4. When two different types tie at the highest score, mediation throws `AmbiguousMessageResolveException`. Two handlers registered for the same type throw `MultipleHandlerFoundException`.

Pipeline handlers registered for a base type run alongside message-specific handlers in their stage. Events are different: direct and indirect main handlers all run, because an event broadcasts to every subscriber. A base-type event handler therefore receives every matching event, and a direct handler does not suppress it.

Good fits for polymorphic dispatch are auditing by actor and correlation, authorization by a required permission on the shared interface, tenant scoping from a tenant property, and pagination checks on a shared paging contract. The shared interface must carry the data the handler reads. When the handler needs no shared property, an open generic handler fits better.

## Apply One Handler to Every Matching Message

An open generic handler has a type parameter in place of the message type, such as `CommandLoggingPreHandler<TCommand> : ICommandPreHandler<TCommand>`. LiteBus closes it at startup for every registered message that satisfies its constraints, so one class provides logging, metrics, or validation wrapping across a module. Registration order does not matter, and a message first seen at dispatch gets its closures at that point.

```csharp
public sealed class CommandLoggingPreHandler<TCommand> : ICommandPreHandler<TCommand>
    where TCommand : ICommand
{
    private readonly ILogger<CommandLoggingPreHandler<TCommand>> _logger;

    public CommandLoggingPreHandler(ILogger<CommandLoggingPreHandler<TCommand>> logger) => _logger = logger;

    public Task PreHandleAsync(TCommand message, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Executing command {CommandType}", typeof(TCommand).Name);
        return Task.CompletedTask;
    }
}
```

Register the open definition explicitly, or let assembly scanning discover it:

| Registration | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `Register(typeof(CommandLoggingPreHandler<>))` | Required outside a scan | The handler never runs for any message |
| `RegisterFromAssembly(...)` for the defining assembly | Optional alternative | Scanned handlers in that assembly never register |
| `RequireExplicitOpenGenerics()` on the messaging builder | Optional | Scanned open generics register with no registration line to review |

```csharp
builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(messaging => messaging.RequireExplicitOpenGenerics());
    liteBus.AddCommands(commands => commands
        .Register(typeof(CommandLoggingPreHandler<>))
        .RegisterFromAssembly(typeof(PlaceOrder).Assembly));
});
```

`RequireExplicitOpenGenerics()` fails composition and names each open generic handler that arrived through a scan until you register it explicitly. One file added to a scanned assembly otherwise inserts a pipeline stage into every message it fits, with no registration line for a reviewer to read. The composition summary reports every open generic handler and how many messages it closed over, whether the rule is on or not.

Use the narrowest constraint that fits. A handler with `where TCommand : ICommand` applies to commands only, and a handler with an additional marker constraint applies to the subset that implements it. Supported shapes are one type parameter binding the message, or two type parameters binding the message and its result type in order through a typed post-handler contract such as `ICommandPostHandler<TCommand, TCommandResult>`. Any other arity throws `UnsupportedOpenGenericHandlerException` at startup, and analyzer LB1005 reports the same shapes at build time.

One registration runs once per mediated message. When both a direct closure and an indirect closure of one generic definition reach a message, the direct closure wins and the indirect closure is dropped for that message. A different handler type that names a base interface is a separate registration and still runs, so a class implementing contracts for both `ICommand` and a concrete command runs twice for that command. The composition summary lists every handler type, so a double run shows up at startup.

Use `[HandlerPriority]` to order a closed open generic handler relative to message-specific handlers in the same stage. The priority cannot move the stage.

## Handle Generic Messages with Generic Handlers

A generic message carries type parameters of its own, and a generic handler matches those parameters structurally. Sending `FindOrder<Guid>` binds the handler parameter to `Guid` and closes both the handler type and the contracts it implements.

```csharp
public sealed record Order(Guid OrderId, Guid CustomerId, decimal TotalAmount, string Status);

public interface IOrderLookup<TId>
{
    Task<Order?> FindAsync(TId id, CancellationToken cancellationToken);
}

public sealed record FindOrder<TId>(TId Id) : IQuery<Order?>;

public sealed class FindOrderHandler<TId> : IQueryHandler<FindOrder<TId>, Order?>
    where TId : notnull
{
    private readonly IOrderLookup<TId> _lookup;

    public FindOrderHandler(IOrderLookup<TId> lookup) => _lookup = lookup;

    public Task<Order?> HandleAsync(FindOrder<TId> query, CancellationToken cancellationToken = default) =>
        _lookup.FindAsync(query.Id, cancellationToken);
}
```

Register the open definition and send closed messages:

```csharp
liteBus.AddQueries(queries => queries.Register(typeof(FindOrderHandler<>)));

var order = await queryMediator.QueryAsync(new FindOrder<Guid>(orderId), cancellationToken).ConfigureAwait(false);
```

The match is structural, so a type parameter can sit anywhere in the message type, including inside another generic type or a generic interface the message implements:

| Handler | Message sent | Closed handler |
| --- | --- | --- |
| `FindOrderHandler<TId>` | `FindOrder<Guid>` | `FindOrderHandler<Guid>` |
| `ListByStatusHandler<T>` | `ListByStatus<Status>` | `ListByStatusHandler<Status>` |
| `RenameHandler<TKey, TEntity>` | `RenameOrder<Product, Guid>` | `RenameHandler<Guid, Product>` |

Constraints decide which closed types a handler accepts. Two handlers for one generic message can divide its closed types between them, for example one constrained to reference types and one to value types. A handler registered for one closed message overrides the generic handler for that message only, and every other closed type still reaches the generic handler. Mediation throws `PipelineContractException` when a handler type parameter appears nowhere in the handled message type, or when a message implements the handled generic interface twice with different type arguments.

Durable contracts close the same rule. A stored handler needs one contract name, one version, and one concrete type for deserialization, so register each closed durable message with its own stable name and never register an open definition such as `ArchiveOrder<>`. See [Transactional Outbox](../durable-messaging/outbox.md).

### When Not to Use Generic Messages

Do not build a generic CRUD surface such as `CreateEntityCommand<TEntity>` or `DeleteEntityCommand<TEntity>` to cover every aggregate. Validation rules, authorization, naming, and failure modes differ per entity, and a generic command hides that intent behind one registration line. Name the operation after the domain fact, such as `PlaceOrder` or `CancelOrder`, and give it its own handler. Reserve generic messages for operations that truly are uniform, such as a lookup by id or a paged list over one read model.

## Choose Between the Mechanisms

Decide in this order:

1. Does the handler need a property from a shared interface? Use polymorphic dispatch and let the handler receive the base type.
2. Should the handler run for every matching message with no shared property? Use an open generic handler with the narrowest constraint that fits.
3. Is the selection a stable call-site context? Use tags, and add a predicate only for runtime facts about the handler.
4. Are the messages themselves uniform across closed types? Use a generic message, and keep domain operations named and concrete.

The mechanisms combine. An order command can carry a universal logging pre-handler from an open generic, a strict checkout pre-handler selected by the public API tag, and an auditing pre-handler resolved through a shared auditable interface, all in one mediation.

## Next

- [The Handler Pipeline](pipeline.md) -- the stages these handlers run in and how direct and indirect handlers join them.
- [Execution Context and Identity](execution-context.md) -- read the tags and identity a mediation resolved.
- [Commands](commands.md) -- register tagged, base-type, and generic handlers on the command builder.
- [Roslyn Analyzers](../reference/analyzers.md) -- LB1005 and LB1011 report unsupported generics and orphan tags.
