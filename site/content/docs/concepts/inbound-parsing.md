# Inbound Parsing

Inbound parsing turns a raw message into a strongly-typed payload once, during mediation, instead of once per handler. A parser validates the raw fields, reports every failure it finds, and on success publishes a parsed value the handlers read through their ordinary constructors. A handler keeps its exact command, query, or event signature, so parsing is an axis-level concern rather than a change to handler contracts. This page covers the parser contracts, where parsing sits in the pipeline, and the composition check that keeps handler requests and registered parsers in agreement.

It assumes the stage model from [The Handler Pipeline](handler-pipeline.md) and the failure reporting from [Validation](validation.md).

## The Parser Contracts

One generic contract describes every parser. `IMessageParser<in TMessage, TParsed>` validates and parses a message of type `TMessage` into a payload of type `TParsed`:

```csharp
public sealed class SubmitOrderParser : ICommandParser<SubmitOrderCommand, ParsedOrder>
{
    public Task<ParseResult<ParsedOrder>> ParseAsync(
        SubmitOrderCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!int.TryParse(command.QuantityText, out var quantity))
        {
            return Task.FromResult(ParseResult.Invalid<ParsedOrder>(
                "the quantity must be a whole number",
                nameof(command.QuantityText),
                "QUANTITY"));
        }

        return Task.FromResult(ParseResult.Valid(
            new ParsedOrder(command.Symbol, quantity)));
    }
}
```

`ParseAsync` returns a `ParseResult<TParsed>` with two cases. `Valid` carries the parsed value. `Invalid` carries the non-empty list of `ValidationFailure` values the parse collected. Both cases are built through the `ParseResult` factories: `ParseResult.Valid(value)`, `ParseResult.Invalid(failures)`, or `ParseResult.Invalid(message, member, code)` for one failure. An `Invalid` result with no failures cannot be constructed; the factory throws instead.

Each messaging axis derives its own contract from `IMessageParser<TMessage, TParsed>`. Register the contract for the axis the message belongs to: `ICommandParser<in TCommand, TParsed>` for commands, `IQueryParser<in TQuery, TParsed>` for queries, and `IEventParser<in TEvent, TParsed>` for events. A parser registers like any other pipeline type on its axis builder:

```csharp
builder.Register<SubmitOrderParser>();
```

## Where Parsing Runs

A parser is a pre-stage handler in the Validator stage, the same stage as validators, and it shares that stage's collect-all-failures aggregation. Guards run first, in the Guard stage, so an unauthorized caller learns nothing from a parse failure. Parsers and validators then run; every one of them runs, and their failures merge into one invalid decision. Shortcuts, pre-handlers, and the main handler run only when the merged result is valid.

That placement gives parsing three properties. A malformed message is refused before it can claim an idempotency key or reach a shortcut, exactly as a validator failure is. A message that fails both parsing and validation reports both sets of failures in one answer. And because the parser runs before any handler is constructed, it cannot hand its value to a handler directly; it publishes the value into the mediation instead, which is the next section's subject.

On failure the mediation ends as it ends for a validator failure: an invalid refusal that a refusal mapper can shape, or a `LiteBusMessageInvalidException` carrying every failure when no mapper applies.

## Reading the Parsed Value

On success the pipeline stores the parsed payload on the ambient execution context under its `ParseResult<TParsed>` slot, scoped to the one mediation that produced it. A handler takes `IParsedMessage<TParsed>` through its constructor and reads `Value`:

```csharp
public sealed class SubmitOrderHandler : ICommandHandler<SubmitOrderCommand, string>
{
    private readonly IParsedMessage<ParsedOrder> _order;

    public SubmitOrderHandler(IParsedMessage<ParsedOrder> order) => _order = order;

    public Task<string> HandleAsync(
        SubmitOrderCommand command,
        CancellationToken cancellationToken = default) =>
        Task.FromResult($"parsed {_order.Value.Quantity} units");
}
```

The handler signature is the ordinary one for the axis. The parsed carrier is registered scoped, so one mediation resolves one instance and a nested mediation resolves its own. Any handler role can take the carrier, not only the main handler: post-handlers and completion handlers observe the same parsed value, because the parser runs in the validator stage ahead of all of them.

Reading `Value` outside a mediation, or in a mediation whose parser did not publish one, throws `HandleContextDataNotFoundException`. That is a wiring error, and composition validation exists to catch it at startup instead.

## Composition Validation

A handler's parsed dependency is visible only in its constructor parameters, so the registry cannot see it as a handler dependency. LiteBus reads those parameters back after every module has built and requires exactly one parser per requested payload: for each message type, every `IParsedMessage<TParsed>` a registered handler requests must match exactly one registered `IMessageParser<TMessage, TParsed>` producing that payload for that message.

Zero matching parsers means the handler would fail on its first read. Two matching parsers means both would publish and the last one to run would win. Either case fails composition with a `PipelineContractException` that names every offender, with its message type and the parsers that matched, because a codebase adopting parsing usually meets several at once.

Payload types compare exactly when closed: a handler requesting `Parsed<string>` matches only a parser producing `Parsed<string>`, never one producing `Parsed<int>`. An open generic request such as `IParsedMessage<Parsed<T>>` compares by generic type definition and matches an open generic parser producing the same shape, because the two close over the same runtime message. A parser registered for a base message type counts for derived messages, since linkage already proves it applies to them; only the payload has to match.

One case composition cannot settle is a parser excluded at runtime by mediation tags. The slot is then empty, and reading `Value` fails the same way a guard that never ran leaves an empty slot. Keep tag-filtered parsers and the handlers that read them under the same mediation tags.

## Next

- [Validation](validation.md) for how validators report failures as values
- [The Handler Pipeline](handler-pipeline.md) for the stage parsing runs in
