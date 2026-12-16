# Command Module

A command is a request for LiteBus to change state through exactly one handler. This page explains how to define a command, handle it, validate it, send it, and defer it for later execution.

> **This page is for** developers who write command handlers.
>
> **After reading it** you can define, handle, and send a command. Continue with [Queries](queries.md).

## Define a Command

```csharp
public sealed record UpdateStockLevelCommand(Guid ProductId, int NewQuantity) : ICommand;

public sealed record CreateProductCommand(string Name, decimal Price) : ICommand<ProductDto>;
```

You pick one of two contracts. Use `ICommand` when the caller only needs success or failure. Use `ICommand<TResult>` when the caller needs a value back, most often the identity of something just created. Model commands as immutable records or classes with `init`-only properties so no step can change them after construction.

Two rules define a command. It is handled by exactly one handler, and it expresses an intent to change something. When no handler survives filtering, mediation throws `NoHandlerFoundException`. When more than one handler at the winning level survives, mediation throws `MultipleHandlerFoundException`. Whenever any direct handler survives, direct handlers win. Handlers registered for a base type apply only when no direct handler does.

Both exceptions name the runtime type of the message, even when the non-generic `SendAsync` erased it to `ICommand`. Name commands as imperatives, such as `CreateProductCommand` or `CancelSubscriptionCommand`.

Returning a value from a state-changing command is a deliberate exception to strict CQS. LiteBus allows it because returning a generated id from the same call avoids forcing a follow-up query. Keep the returned value small. A command is not a query.

## Handle a Command

```csharp
public sealed class UpdateStockLevelCommandHandler : ICommandHandler<UpdateStockLevelCommand>
{
    private readonly IProductRepository _repository;

    public UpdateStockLevelCommandHandler(IProductRepository repository) => _repository = repository;

    public async Task HandleAsync(UpdateStockLevelCommand command, CancellationToken cancellationToken = default)
    {
        var product = await _repository.GetAsync(command.ProductId, cancellationToken);
        product.SetStock(command.NewQuantity);
        await _repository.SaveAsync(product, cancellationToken);
    }
}
```

| Command | Handler interface | Method |
| --- | --- | --- |
| `ICommand` | `ICommandHandler<TCommand>` | `Task HandleAsync(TCommand, CancellationToken)` |
| `ICommand<TResult>` | `ICommandHandler<TCommand, TResult>` | `Task<TResult> HandleAsync(TCommand, CancellationToken)` |

The handler holds the business logic and is the one place a command runs. Inject dependencies through the constructor. Handlers resolve from the container per mediation, so a scoped dependency such as a database context resolves once for each mediation.

## Command Validation

```csharp
public sealed class CreateProductValidator : ICommandValidator<CreateProductCommand>
{
    public Task<Validity> ValidateAsync(CreateProductCommand command, CancellationToken cancellationToken = default)
    {
        if (command.Price <= 0)
            return Task.FromResult(Validity.Invalid("Price must be positive.", nameof(command.Price)));

        return Task.FromResult(Validity.Valid);
    }
}
```

A validator answers whether a command is well formed and nothing else. Return `Validity.Valid` when nothing is wrong and `Validity.Invalid` with each failure you found. Every validator runs. LiteBus collects the failures, so the caller sees all of them at once. A failed validation reports `MediationOutcome.Invalid` and never reaches the main handler.

Use `ICommandPreHandler<TCommand>` with `PreHandleAsync` for checks that need current state rather than the command's own shape, such as confirming a name is still unique. Throwing in a pre-handler stops the pipeline before any state changes.

## Reactions After Handling

```csharp
public sealed class PublishProductCreated : ICommandPostHandler<CreateProductCommand, ProductDto>
{
    private readonly IEventMediator _eventMediator;

    public PublishProductCreated(IEventMediator eventMediator) => _eventMediator = eventMediator;

    public Task PostHandleAsync(CreateProductCommand command, ProductDto? result, CancellationToken cancellationToken = default)
    {
        return result is null
            ? Task.CompletedTask
            : _eventMediator.PublishAsync(new ProductCreatedEvent(result.Id), cancellationToken: cancellationToken);
    }
}
```

A post-handler runs after the main handler returns successfully, and it receives the command plus its result. Use it to publish a follow-up event or refresh a cache. `ICommandPostHandler<TCommand, TResult>` receives the typed result, and `ICommandPostHandler<TCommand>` receives it as `object?`.

```csharp
public sealed class LogPaymentFailure : ICommandErrorHandler<ProcessPaymentCommand>
{
    private readonly ILogger<LogPaymentFailure> _logger;

    public LogPaymentFailure(ILogger<LogPaymentFailure> logger) => _logger = logger;

    public Task HandleErrorAsync(
        MessageErrorContext<ProcessPaymentCommand, object> context,
        CancellationToken cancellationToken = default)
    {
        _logger.LogError(context.Exception, "Payment failed.");
        return Task.CompletedTask;
    }
}
```

An error handler runs when any stage throws. By default the outcome stays `MessageErrorOutcome.Unhandled` and LiteBus rethrows the original exception with its stack trace intact. Set `context.Outcome` to `MessageErrorOutcome.Handled` to recover. For a result-bearing command, also set `context.HandledResult` to the fallback value the caller receives.

A `Handled` outcome on a result-bearing command recovers the mediation even without a usable `HandledResult`; the caller then receives the default value for the result type. Set `HandledResult` to hand the caller a fallback value instead.

## Send a Command

```csharp
public async Task<ActionResult<ProductDto>> Create(
    CreateProductCommand command,
    [FromServices] ICommandMediator commandMediator,
    CancellationToken cancellationToken)
{
    var product = await commandMediator.SendAsync(command, cancellationToken: cancellationToken);
    return CreatedAtAction(nameof(GetById), new { id = product.Id }, product);
}
```

Inject `ICommandMediator` and call `SendAsync`. The signatures you call most are:

```csharp
Task SendAsync(ICommand command, CommandMediationSettings? commandMediationSettings = null, CancellationToken cancellationToken = default);
Task<TCommandResult> SendAsync<TCommandResult>(ICommand<TCommandResult> command, CommandMediationSettings? commandMediationSettings = null, CancellationToken cancellationToken = default);
```

Pass `CommandMediationSettings` to filter handlers per call with tags or a predicate, or to carry context items through the pipeline. See [Handler Filtering](handler-filtering.md). When a refusal is a routine branch rather than a fault, call `TrySendAsync` and read the outcome value instead of catching an exception. To check whether a command would be permitted without running it, call `EvaluateAsync`. See [Refusal as a Value](handler-pipeline.md#refusal-as-a-value).

## Send Several Commands Atomically

```csharp
public async Task SettleAsync(
    DateOnly businessDay,
    [FromServices] ICommandBatchMediator batches,
    CancellationToken cancellationToken)
{
    IReadOnlyList<ICommand> commands =
    [
        new CloseBusinessDayCommand(businessDay),
        new AccrueFeesCommand(businessDay),
        new NotifyMerchantsCommand(businessDay),
    ];

    await batches.SendManyAsync(commands, cancellationToken: cancellationToken);
}
```

Inject `ICommandBatchMediator` and call `SendManyAsync` when several commands must commit together or not at all. The batch runs them one at a time in list order through one scope and commits the unit of work once after all of them; the first denial, validation failure, fault, or cancellation stops the batch and rolls back. When a refusal is a routine branch rather than a fault, call `TrySendManyAsync` and read the `CommandBatchResult` instead of catching an exception. See [Command batches](../catalog/mediator/command-batches.md) for the execution order, the idempotency and audit behavior, the telemetry names, and the test double.

## Forbidding Nested Commands

```csharp
builder.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly)
    .ForbidNestedCommands());
```

Each command commits in its own pipeline, so a nested send commits before the outer command finishes: when the outer command then fails, the inner change is already stored with nothing to undo it. With `ForbidNestedCommands()`, sending a command while the enclosing mediation already handles a command throws `NestedMediationException` naming both message types, before the inner pipeline starts. Only a command under a command is denied. A query nested in a command stays allowed, an event published through the outbox is not nesting, and an event published in process from a command is allowed; a command sent from that event's handler is denied, because the command ancestor is found through the chain. A reaction to a stored envelope runs as a root mediation with a cause and no parent, so a command sent from an outbox or inbox reaction is not nested and stays allowed. Calling this twice on one composition fails with the registry's duplicate-module error.

The exception carries `OuterMessageType`, `InnerMessageType`, a human-readable `Reason`, and the code `commands.nested-command` a boundary can switch on. The check runs as an `IMediationNestingRule` evaluated before the inner pipeline starts, so an application adds its own rules, such as an exemption that allows a named inner command under a named outer one, by registering them for collection resolution. See [Execution Context](execution-context.md) for the `Parent` chain the rule reads.

Analyzer LB1023 is the build-time counterpart. It reports a command handler, pre-handler, or post-handler that sends a command, sends a batch of commands, publishes an event, or mediates another message through `ICommandMediator`, `ICommandBatchMediator`, `IEventMediator`, or `IMessageMediator` inside its handle method. Reads through `IQueryMediator` and `EvaluateAsync` guard checks are not reported, because they nest no unit of work. The rule reports only when `litebus_forbid_nested_commands` is `true`, because the analyzer cannot see a `ForbidNestedCommands()` call made in another compilation:

```ini
# .editorconfig
[*.cs]
litebus_forbid_nested_commands = true
```

Without the option the rule reports nothing. The analyzer reads both `.editorconfig` and `.globalconfig` entries, and a per-file section overrides the project-wide value. The runtime setting stays the guarantee.

## Defer a Command to the Inbox

```csharp
var receipt = await inbox.AcceptAsync(
    InboxAcceptItem<ProcessPaymentCommand>.From(
        new ProcessPaymentCommand(orderId, amount),
        InboxAcceptMetadata.Immediate with
        {
            Idempotency = new Idempotency.Keyed($"payment:{orderId}")
        }),
    cancellationToken);
```

`SendAsync` runs the command now in the current process. `IInbox.AcceptAsync` stores it instead and returns a receipt. A processor runs it later with at-least-once delivery. Defer only commands without a result, because a stored command runs with no caller waiting for a value. Make deferred handlers safe to run twice by keying them on an idempotency value. See [Inbox](../reliable-messaging/inbox.md) for the stores, dispatch adapters, and the processor.

## Details

- See [The Handler Pipeline](handler-pipeline.md) for the full stage order, including guards, shortcuts, global versus specific handlers, and refusal mapping. That page is authoritative when the two pages seem to differ.
- Keep commands to one business action, define them as immutable messages, and reject bad input in validators and pre-handlers before the main handler runs.

## Next

- [Queries](queries.md) for reads with a single result or a stream
- [The Handler Pipeline](handler-pipeline.md) for the full stage order
- [Inbox](../reliable-messaging/inbox.md) for durable command execution
