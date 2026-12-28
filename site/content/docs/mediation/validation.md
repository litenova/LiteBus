# Validation and Inbound Parsing

Validators check that a message is well-formed and return every failure as a value instead of throwing. You register one validator per message contract, and LiteBus runs all of them before any shortcut or handler sees the message.

Prerequisites: [The Handler Pipeline](pipeline.md) and [Commands](commands.md).

## Why and When to Use

A malformed order with a negative total should reach the caller as a fixable input problem, not as a denied request and not as a fault with a stack trace. LiteBus keeps the three pipeline questions apart so each answer reaches the right reader:

| Question | Contract | Outcome |
| --- | --- | --- |
| May this happen? | `ICommandGuard<TCommand>` | `Denied` |
| Is this well-formed? | `ICommandValidator<TCommand>` | `Invalid` |
| Is this already answered? | `ICommandShortcut<TCommand>` | `Answered` |

You choose a validator when the same message would be wrong no matter who sends it: a blank customer id, a non-positive amount, or an unknown currency code. You choose a guard when the answer depends on the caller, and a shortcut when the question is whether the work already happened. Do not put authorization, tenant checks, or side effects in a validator. A validator reports failures and changes nothing.

Inbound parsing covers the related case where the message carries raw text that needs conversion before any handler can use it, such as a quantity sent as text from a webhook or a partner file. A parser validates and converts once per mediation, and every handler then reads the typed payload.

## Write a Validator That Collects Every Failure

A validator returns `Validity` from `ValidateAsync`. `Validity.Valid` means the message is well-formed, and `Validity.Invalid` carries one or more `ValidationFailure` values. Each failure carries a message written for a person, plus an optional member name and machine-readable code that a caller or an HTTP problem mapping can use without parsing prose.

```csharp
public sealed record PlaceOrder(Guid CustomerId, decimal TotalAmount, string CurrencyCode) : ICommand<Guid>;

public sealed class PlaceOrderValidator : ICommandValidator<PlaceOrder>
{
    public Task<Validity> ValidateAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        var failures = new List<ValidationFailure>();

        if (command.CustomerId == Guid.Empty)
        {
            failures.Add(new ValidationFailure(
                "CustomerId is required.",
                nameof(command.CustomerId),
                "CUSTOMER_REQUIRED"));
        }

        if (command.TotalAmount <= 0m)
        {
            failures.Add(new ValidationFailure(
                "TotalAmount must be positive.",
                nameof(command.TotalAmount),
                "AMOUNT_NOT_POSITIVE"));
        }

        if (string.IsNullOrWhiteSpace(command.CurrencyCode))
        {
            failures.Add(new ValidationFailure(
                "CurrencyCode is required.",
                nameof(command.CurrencyCode)));
        }

        return Task.FromResult(Validity.Invalid(failures));
    }
}
```

`Validity.Invalid` over an empty sequence returns `Validity.Valid`, so the success path needs no separate branch. For one failure, use the short form: `Validity.Invalid("TotalAmount must be positive.", nameof(command.TotalAmount))`.

The command, query, and event contracts are `ICommandValidator<TCommand>`, `IQueryValidator<TQuery>`, and `IEventValidator<TEvent>`. Each one derives from `IMessageValidator<TMessage>`.

Validators aggregate. Every validator registered for a message runs, global validators first and then message-specific ones, and the stage merges all failures into one invalid decision. Guards stop at the first refusal because the caller needs one reason. A caller fixing a malformed order wants every problem in one answer instead of one problem per round trip. `[HandlerPriority]` orders validators among themselves, and it cannot move the validation stage.

## Register Validators

You register validators on the axis builder, next to the handlers, or you let assembly scanning find them:

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Register handlers and validators from your assembly | Required | No validator runs and no handler handles the message |
| Register a validator from another assembly by type | Required for that case | That validator never runs for the message |
| Register a refusal mapper for invalid outcomes | Optional | The caller receives `LiteBusMessageInvalidException` |

```csharp
builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(_ => { });
    liteBus.AddCommands(commands => commands
        .RegisterFromAssembly(typeof(PlaceOrder).Assembly)
        .UseUnitOfWork<OrderUnitOfWork>());
});
```

Assembly scanning registers the validator and the handler together. When a validator lives in a shared library, name it explicitly with `commands.Register<PlaceOrderValidator>()` from that assembly.

## Read Failures as the Caller

By default, an invalid message reaches the caller as `LiteBusMessageInvalidException`, and every failure is available on its `Failures` property:

```csharp
try
{
    await commandMediator.SendAsync(command, cancellationToken).ConfigureAwait(false);
}
catch (LiteBusMessageInvalidException invalid)
{
    return Results.ValidationProblem(invalid.Failures
        .GroupBy(failure => failure.Member ?? string.Empty)
        .ToDictionary(
            group => group.Key,
            group => group.Select(failure => failure.Message).ToArray()));
}
```

An invalid outcome is a decision, not a fault. It does not reach error handlers, and durable dispatch treats it as terminal, so a processor does not retry a message that fails identically on every attempt. When your API returns a result type for failures, register a refusal mapper instead and the exception never happens. One mapper registered against `ICommand` covers every command that produces that result type, and a mapper registered against a concrete message wins over it. See [Decisions and Refusals](decisions-and-refusals.md) for the mapper contracts.

## Adapt FluentValidation

When your validators already use FluentValidation, wrap `IValidator<TCommand>` in a small adapter instead of rewriting each rule. The adapter implements `ICommandValidator<TCommand>` and converts the FluentValidation result into `Validity`:

```csharp
using FluentValidation;

public sealed class ExternalValidatorAdapter<TCommand> : ICommandValidator<TCommand>
    where TCommand : ICommand
{
    private readonly IValidator<TCommand> _validator;

    public ExternalValidatorAdapter(IValidator<TCommand> validator) => _validator = validator;

    public async Task<Validity> ValidateAsync(TCommand command, CancellationToken cancellationToken = default)
    {
        var result = await _validator.ValidateAsync(command, cancellationToken).ConfigureAwait(false);

        return Validity.Invalid(result.Errors.Select(error =>
            new ValidationFailure(error.ErrorMessage, error.PropertyName, error.ErrorCode)));
    }
}
```

Register the concrete adapter for each command, or register the adapter as an open generic handler for the commands you configure. Adapted validators and hand-written validators collect together in the same mediation, because both return `Validity` to the same stage.

## Convert a Throwing Validator in Stages

A validator that reports malformed input by throwing turns a fixable input problem into a fault. Error handlers see it, the mediation reports `Failed`, and an audit trail cannot tell it apart from a database timeout. The `Validity` contract makes that body fail to compile, which is deliberate.

When a codebase has too many throwing validators to convert in one change, derive from `ThrowingCommandValidator<TCommand, TException>` and convert module by module. Only the named exception type becomes `Validity`; any other exception still faults the mediation:

```csharp
public sealed class PlaceOrderFluentValidator : ThrowingCommandValidator<PlaceOrder, ValidationException>
{
    private readonly IValidator<PlaceOrder> _validator;

    public PlaceOrderFluentValidator(IValidator<PlaceOrder> validator) => _validator = validator;

    protected override async Task ValidateOrThrowAsync(PlaceOrder command, CancellationToken cancellationToken)
    {
        var result = await _validator.ValidateAsync(command, cancellationToken).ConfigureAwait(false);

        if (!result.IsValid)
        {
            throw new ValidationException(result.Errors);
        }
    }

    protected override Validity Describe(ValidationException exception) =>
        Validity.Invalid(exception.Errors.Select(error =>
            new ValidationFailure(error.ErrorMessage, error.PropertyName, error.ErrorCode)));
}
```

Treat the throwing base as scaffolding with a deletion plan. A throwing body stops at the first problem it throws on, so a message with three malformed fields can still report one failure. Convert validators to return `Validity` directly, and remove the base class when the last throwing validator is gone.

## Parse Raw Input Once

A parser validates raw fields and publishes a typed payload that handlers read through their constructors. The handler keeps its ordinary command signature, so parsing stays an axis concern and no handler contract changes.

`IMessageParser<TMessage, TParsed>` is the generic contract. `ICommandParser<TCommand, TParsed>`, `IQueryParser<TQuery, TParsed>`, and `IEventParser<TEvent, TParsed>` specialize it per axis. `ParseAsync` returns `ParseResult<TParsed>`: `Valid` carries the payload, and `Invalid` carries every failure the parse collected. Build results with `ParseResult.Valid(value)`, `ParseResult.Invalid(failures)`, or `ParseResult.Invalid(message, member, code)` for one failure. An invalid result with no failures cannot be constructed.

```csharp
public sealed record SubmitOrderText(string Symbol, string QuantityText) : ICommand<string>;

public sealed record ParsedOrder(string Symbol, int Quantity);

public sealed class SubmitOrderParser : ICommandParser<SubmitOrderText, ParsedOrder>
{
    public Task<ParseResult<ParsedOrder>> ParseAsync(
        SubmitOrderText command,
        CancellationToken cancellationToken = default)
    {
        if (!int.TryParse(command.QuantityText, out var quantity))
        {
            return Task.FromResult(ParseResult.Invalid<ParsedOrder>(
                "QuantityText must be a whole number.",
                nameof(command.QuantityText),
                "QUANTITY"));
        }

        return Task.FromResult(ParseResult.Valid(new ParsedOrder(command.Symbol, quantity)));
    }
}
```

Parsers run in the validation stage, after guards and alongside validators, and their failures merge into the same invalid decision. Guards run first, so an unauthorized caller learns nothing from a parse failure. Shortcuts, pre-handlers, and the main handler run only when the merged result is valid, so a malformed message never claims an idempotency key or a cached answer.

On success, the pipeline stores the payload on the execution context for this one mediation. A handler takes `IParsedMessage<TParsed>` through its constructor and reads `Value`. Post-handlers, error handlers, and completion handlers can take the same carrier, because the parser runs ahead of all of them:

```csharp
public sealed class SubmitOrderHandler : ICommandHandler<SubmitOrderText, string>
{
    private readonly IParsedMessage<ParsedOrder> _order;

    public SubmitOrderHandler(IParsedMessage<ParsedOrder> order) => _order = order;

    public Task<string> HandleAsync(SubmitOrderText command, CancellationToken cancellationToken = default) =>
        Task.FromResult($"parsed {_order.Value.Quantity} units of {_order.Value.Symbol}");
}
```

Reading `Value` outside a mediation, or in a mediation whose parser published nothing, throws `HandleContextDataNotFoundException`. Composition validation catches that wiring error at startup.

## Composition Checks Parsers Against Handlers

A handler dependency on `IParsedMessage<TParsed>` is visible only in its constructor, so LiteBus checks constructor parameters after every module builds. For each message type, every `IParsedMessage<TParsed>` a registered handler requests must match exactly one registered parser that produces that payload for that message. Zero matches mean the handler would fail on its first read. Two matches mean both parsers publish and the last one to run wins. Either case fails composition with a `PipelineContractException` that names every offender, its message type, and the parsers that matched.

Payload types compare exactly when closed: `IParsedMessage<ParsedValue<string>>` matches only a parser producing `ParsedValue<string>`, never one producing `ParsedValue<int>`. An open generic request such as `IParsedMessage<ParsedValue<T>>` compares by generic type definition. A parser registered for a base message type counts for derived messages, because linkage already proves it applies.

One case composition cannot settle is a parser excluded at runtime by mediation tags (see [Routing, Filtering, and Generic Handlers](routing-and-dispatch.md)). The slot is then empty. Keep a tag-filtered parser and the handlers that read its payload under the same mediation tags.

## Next

- [The Handler Pipeline](pipeline.md) -- the stage order that places guards, validators, and parsers.
- [Decisions and Refusals](decisions-and-refusals.md) -- shape invalid outcomes through refusal mappers.
- [Commands](commands.md) -- register validators and parsers on the command builder.
