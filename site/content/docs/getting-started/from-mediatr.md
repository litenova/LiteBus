# Migrating from MediatR

You map MediatR requests, notifications, and pipeline behaviors onto LiteBus commands, queries, events, and pipeline stages. This page gives side-by-side tables and a step-by-step conversion using one order flow throughout. You keep your handler logic and replace the mediator calls, registration, and cross-cutting wrappers.

Prerequisites: [Getting Started](README.md) and [Commands](../mediation/commands.md).

## Why and When to Use

You gain three things from the move when your requests mix reads and writes in one `IRequest<T>` shape: the message type states whether it changes state (`ICommand`), reads state (`IQuery`), or announces a fact (`IEvent`), so a reviewer sees the intent without opening the handler. Cross-cutting work attaches to a named pipeline stage instead of code placed around a `next()` call, which removes shared local state between the before and after halves of a behavior. Durable delivery comes with the framework: commands can wait in an inbox and events can publish from an outbox, where MediatR stops at the in-process call.

Stay on MediatR when one request abstraction suits your codebase, when your behaviors already meet your needs, or when you depend on community packages built for MediatR. LiteBus can run beside MediatR during a migration; move one message family at a time.

## Side-by-Side Mapping

| Concern | MediatR | LiteBus |
| --- | --- | --- |
| Write with no result | `IRequest` | `ICommand` |
| Write with a result | `IRequest<T>` | `ICommand<T>` |
| Read with a result | `IRequest<T>` by convention | `IQuery<T>` |
| Streaming read | `IStreamRequest<T>` | `IStreamQuery<T>` |
| Fact with many handlers | `INotification` | `IEvent` or any plain type |
| Write handler | `IRequestHandler<TReq, TRes>` | `ICommandHandler<TCmd, TRes>` |
| Read handler | `IRequestHandler<TReq, TRes>` | `IQueryHandler<TQry, TRes>` |
| Fact handler | `INotificationHandler<T>` | `IEventHandler<T>` |
| Send a write | `IMediator.Send` | `ICommandMediator.SendAsync` |
| Send a read | `IMediator.Send` | `IQueryMediator.QueryAsync` |
| Publish a fact | `IMediator.Publish` | `IEventMediator.PublishAsync` |
| Work before handler | Behavior code before `next()` | Guard, validator, shortcut, pre-handler, context loader |
| Work after handler | Behavior code after `next()` | Post-handler |
| Work on failure | `try`/`catch` around `next()` | Error handler |
| Work on every ending | Behavior `finally` block | Completion handler |
| Handler registration | `AddMediatR` assembly scan | `RegisterFromAssembly` per axis builder |
| Stored message shape | Hand-written envelope | Contract registration with name and version |
| Durable delivery | External library or hand-written retry | Inbox and outbox modules with processors |

Handler methods in LiteBus are named `HandleAsync`. Publish and send calls resolve handlers from the message registry that registration filled, not from the service provider at call time.

## Contracts and Handlers

MediatR states one request shape for writes and reads, and the notification shape for facts:

```csharp
public sealed record PlaceOrderCommand(Guid CustomerId, decimal TotalAmount) : IRequest<Guid>;

public sealed record GetOrderQuery(Guid OrderId) : IRequest<OrderSummary?>;

public sealed record OrderPlaced(Guid OrderId) : INotification;
```

LiteBus splits the request shape by intent and gives each side its own handler interface:

```csharp
public sealed record PlaceOrder(Guid CustomerId, decimal TotalAmount) : ICommand<Guid>;

public sealed record GetOrderSummary(Guid OrderId) : IQuery<OrderSummary?>;

public sealed record OrderPlaced(Guid OrderId) : IEvent;

public sealed class PlaceOrderHandler : ICommandHandler<PlaceOrder, Guid>
{
    private readonly IOrderGateway _orders;

    public PlaceOrderHandler(IOrderGateway orders) => _orders = orders;

    public async Task<Guid> HandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        var orderId = Guid.NewGuid();
        await _orders.CreateAsync(orderId, command.CustomerId, command.TotalAmount, cancellationToken)
            .ConfigureAwait(false);
        return orderId;
    }
}
```

A no-result write implements `ICommand` and pairs with `ICommandHandler<TCommand>`. A fact type may stay a plain record with no marker interface; `IEventMediator.PublishAsync<TEvent>` accepts any type, and the outbox contract registration names the stored shape for durable publication. Read [Queries and Streaming](../mediation/queries.md) and [Events](../mediation/events.md) for the full contract set, including `IReadOnlyMessage`, `IStreamMessage<T>`, and `IProducesResult<T>` for direct mediation through `IMessageMediator`.

Call sites change name only. `Send` becomes `SendAsync` for commands, `QueryAsync` for queries, and `PublishAsync` for events:

```csharp
var orderId = await commandMediator.SendAsync(new PlaceOrder(customerId, totalAmount), cancellationToken: cancellationToken);
var summary = await queryMediator.QueryAsync(new GetOrderSummary(orderId), cancellationToken: cancellationToken);
await eventMediator.PublishAsync(new OrderPlaced(orderId), cancellationToken: cancellationToken);
```

## Pipeline Behaviors Become Pipeline Stages

MediatR wraps the handler in `IPipelineBehavior<TRequest, TResponse>` delegates. Code before `next()` runs before the handler, code after `next()` runs after it, and one behavior instance carries state between the two halves. LiteBus has no wrapping delegate. Each message runs nine named stages in a fixed order: guards, validators, shortcuts, pre-handlers, context loaders, the main handler, post-handlers, error handlers on unhandled faults, and completion handlers on every ending. You attach each piece of behavior work to the stage that matches its position.

| Behavior concern | MediatR | LiteBus stage |
| --- | --- | --- |
| Permit or refuse | Check before `next()`, throw to stop | Guard returns a `Verdict` |
| Input well-formedness | Throw from behavior code | Validator returns `Validity` with failures |
| Answer without handler | Return a value, skip `next()` | Shortcut answers, denies, or passes |
| Setup before handler | Code before `next()` | Pre-handler |
| Load data for handler | Load before `next()`, hand over in a local | Context loader loads `IMessageContext<TContext>` |
| Record after success | Code after `next()` | Post-handler |
| React to failure | `catch` around `next()` | Error handler sets the outcome |
| Always run at the end | `finally` in a behavior | Completion handler |
| Applies to all messages | Open generic behavior | Open generic stage handler, or a handler on a base interface |

A logging behavior becomes a pre-handler and a post-handler. The two halves share no local state, and the post-handler runs only after a successful handler:

```csharp
public sealed class PlaceOrderLoggingPre : ICommandPreHandler<PlaceOrder>
{
    public Task PreHandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        Console.WriteLine($"Handling {typeof(PlaceOrder).Name}");
        return Task.CompletedTask;
    }
}

public sealed class PlaceOrderLoggingPost : ICommandPostHandler<PlaceOrder, Guid>
{
    public Task PostHandleAsync(PlaceOrder command, Guid? result, CancellationToken cancellationToken = default)
    {
        Console.WriteLine($"Handled {typeof(PlaceOrder).Name}");
        return Task.CompletedTask;
    }
}
```

Validation moves from throwing behavior code to a validator that returns failures as a value. The pipeline reports a refused or invalid ending as a distinct outcome, and the `TrySendAsync` and `TryQueryAsync` mediator methods return that ending instead of throwing. Read [The Handler Pipeline](../mediation/pipeline.md) and [Decisions and Refusals](../mediation/decisions-and-refusals.md) for stage order, verdicts, and refusal mapping.

## Step-by-Step Migration

Work through the steps in this order, converting one order flow first (place order, read order summary, publish order placed) and then repeating the pattern for the remaining message families.

1. Split each `IRequest<T>` by intent. Writes become `ICommand` or `ICommand<T>`; reads become `IQuery<T>`; streaming reads become `IStreamQuery<T>`. The split is the conversion with the highest value, because it makes read/write intent visible in every signature.
2. Rename handler interfaces and methods: `IRequestHandler<,>` becomes `ICommandHandler<,>` or `IQueryHandler<,>`, `INotificationHandler<T>` becomes `IEventHandler<T>`, and `Handle` becomes `HandleAsync`. Handler bodies carry over unchanged apart from the signature.
3. Replace `IMediator.Send` with `ICommandMediator.SendAsync` for writes and `IQueryMediator.QueryAsync` for reads. Replace `IMediator.Publish` with `IEventMediator.PublishAsync`. Keep plain message types as plain records where they were plain.
4. Replace DI registration. Remove `AddMediatR` and register each axis from the LiteBus builder; call `RegisterFromAssembly` once per assembly on each semantic module builder you use:

   ```csharp
   services.AddLiteBus(builder =>
   {
       var assembly = typeof(PlaceOrderHandler).Assembly;

       builder.AddMessaging(messaging =>
           messaging.Contracts.Register<OrderPlaced>("orders.events.placed", 1));
       builder.AddCommands(commands => commands.RegisterFromAssembly(assembly));
       builder.AddQueries(queries => queries.RegisterFromAssembly(assembly));
       builder.AddEvents(events => events.RegisterFromAssembly(assembly));
   });
   ```

5. Register a stable contract name and version for every type you store in the inbox or outbox, on the inbox builder and the outbox builder. In-process mediation needs no contract registration.
6. Convert each behavior stage by stage using the table above. Split before/after pairs into a pre-handler and a post-handler. Convert validation exceptions into a validator returning `Validity.Invalid(...)`. Convert permission checks into a guard returning `Verdict.Allow` or `Verdict.Deny(...)`. Convert cache and idempotency answers into a shortcut. Register stage handlers as ordinary types in the scanned assemblies; registration discovers them with the main handlers.
7. Replace hand-written retry and publish-after-commit code with the durable modules. Accept commands through `IInbox.AcceptAsync` and enqueue events through `IOutbox.EnqueueAsync`, then enable a processor on each builder. Mediation alone persists nothing, so keep direct mediation for work that needs no restart survival.
8. Turn on the nesting guards on the commands builder so a handler cannot open a second unit of work by sending another command:

   ```csharp
   builder.AddCommands(commands => commands
       .RegisterFromAssembly(assembly)
       .ForbidNestedCommands()
       .ForbidMultipleCommandsPerScope());
   ```

9. Wire operations the way the host expects: processors register through the module builders, management routes map through `AddLiteBusManagementEndpoints()`, and probe results surface through the ASP.NET Core health check registration. Read [Hosting, Dependency Injection, and OpenTelemetry](../integrations/hosting-and-di.md) before you compose the final host.

Two analyzer rules cover the mistakes this migration introduces most often. LB1003 warns when a query handler depends on write APIs, which catches a read that kept a command dependency during the split in step 1. LB1004 reports a result-producing `ICommand<TResult>` stored in the inbox; only `ICommand` with no result may enter the inbox. See [Roslyn Analyzers](../reference/analyzers.md).

## Durable Messaging Patterns

MediatR has no inbox or outbox. The patterns MediatR applications hand-write map onto LiteBus modules as follows:

| MediatR pattern | LiteBus replacement |
| --- | --- |
| Retry a failed handler in memory | Inbox processor with lease, retry, and dead-letter storage |
| Publish after `SaveChanges` | EF Core transactional outbox plus `ITransactionalOutbox<TContext>` |
| Defer work to a background thread | Visibility set on the accept or enqueue item metadata |
| Idempotent webhook handling | `IInbox.AcceptAsync` with a keyed idempotency value on the item |
| Schedule a timeout or reminder | Saga with timeouts on the inbox or outbox builder |

An ASP.NET Core host with EF Core storage follows the complete registration in [ASP.NET Core, EF Core, and Transactional Outbox](aspnetcore-efcore-outbox.md). The [Durable Messaging Walkthrough](../durable-messaging/walkthrough.md) runs the inbox and outbox end to end.

## Next

- [Commands](../mediation/commands.md) for command contracts, handlers, and batch sending.
- [The Handler Pipeline](../mediation/pipeline.md) for stage order and the stage handler interfaces.
- [LiteBus Cheat Sheet](cheat-sheet.md) for the one-page registration and mediation reference.
- [Durable Messaging Walkthrough](../durable-messaging/walkthrough.md) for inbox and outbox setup.
