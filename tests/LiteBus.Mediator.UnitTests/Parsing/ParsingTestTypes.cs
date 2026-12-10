using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries.Abstractions;

namespace LiteBus.Mediator.UnitTests.Parsing;

/// <summary>
///     A command carrying raw boundary primitives a parser turns into a <see cref="ParsedOrder" />.
/// </summary>
internal sealed class SubmitParsedOrderCommand : ICommand<string>
{
    /// <summary>
    ///     Gets or sets the raw symbol text, which must be supplied to be well-formed.
    /// </summary>
    public string? Symbol { get; set; }

    /// <summary>
    ///     Gets or sets the raw quantity text, which must parse as a whole number.
    /// </summary>
    public string? QuantityText { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether the caller is permitted to submit the order.
    /// </summary>
    public bool IsPermitted { get; set; } = true;

    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }

    /// <summary>
    ///     Gets the names of the stages that ran, in the order they ran.
    /// </summary>
    public List<string> StagesRun { get; } = [];
}

/// <summary>
///     The strongly-typed order a parser produces from a <see cref="SubmitParsedOrderCommand" />.
/// </summary>
internal sealed class ParsedOrder
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ParsedOrder" /> class.
    /// </summary>
    /// <param name="symbol">The validated symbol.</param>
    /// <param name="quantity">The parsed quantity.</param>
    public ParsedOrder(string symbol, int quantity)
    {
        Symbol = symbol;
        Quantity = quantity;
    }

    /// <summary>
    ///     Gets the validated symbol.
    /// </summary>
    public string Symbol { get; }

    /// <summary>
    ///     Gets the parsed quantity.
    /// </summary>
    public int Quantity { get; }
}

/// <summary>
///     Parses a <see cref="SubmitParsedOrderCommand" /> into a <see cref="ParsedOrder" /> during the validator stage.
/// </summary>
internal sealed class SubmitParsedOrderParser : ICommandParser<SubmitParsedOrderCommand, ParsedOrder>
{
    /// <inheritdoc />
    public Task<ParseResult<ParsedOrder>> ParseAsync(
        SubmitParsedOrderCommand message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        message.StagesRun.Add("parser");

        List<ValidationFailure>? failures = null;

        if (string.IsNullOrWhiteSpace(message.Symbol))
        {
            failures = [new ValidationFailure("the symbol must be supplied", nameof(SubmitParsedOrderCommand.Symbol), "SYMBOL")];
        }

        if (!int.TryParse(message.QuantityText, out var quantity))
        {
            (failures ??= []).Add(
                new ValidationFailure(
                    "the quantity must be a whole number",
                    nameof(SubmitParsedOrderCommand.QuantityText),
                    "QUANTITY"));
        }

        return Task.FromResult<ParseResult<ParsedOrder>>(
            failures is null
                ? ParseResult.Valid(new ParsedOrder(message.Symbol!, quantity))
                : ParseResult.Invalid<ParsedOrder>(failures));
    }
}

/// <summary>
///     Handles a <see cref="SubmitParsedOrderCommand" /> using the parsed order rather than the raw primitives.
/// </summary>
internal sealed class SubmitParsedOrderHandler : ICommandHandler<SubmitParsedOrderCommand, string>
{
    /// <summary>
    ///     The parsed order the validator-stage parser published for this mediation.
    /// </summary>
    private readonly IParsedMessage<ParsedOrder> _parsed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SubmitParsedOrderHandler" /> class.
    /// </summary>
    /// <param name="parsed">The parsed order the validator-stage parser published for this mediation.</param>
    public SubmitParsedOrderHandler(IParsedMessage<ParsedOrder> parsed)
    {
        _parsed = parsed;
    }

    /// <inheritdoc />
    public Task<string> HandleAsync(SubmitParsedOrderCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        message.HandlerRan = true;

        return Task.FromResult($"ordered:{_parsed.Value.Symbol}:{_parsed.Value.Quantity}");
    }
}

/// <summary>
///     Reports a <see cref="SubmitParsedOrderCommand" /> with no symbol.
/// </summary>
/// <remarks>
///     Registered alongside <see cref="SubmitParsedOrderParser" /> so a command failing both proves the validator
///     stage collects parser failures together with validator failures rather than stopping at the first.
/// </remarks>
internal sealed class SubmitParsedOrderValidator : ICommandValidator<SubmitParsedOrderCommand>
{
    /// <inheritdoc />
    public Task<Validity> ValidateAsync(SubmitParsedOrderCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult(
            string.IsNullOrWhiteSpace(message.Symbol)
                ? Validity.Invalid("the symbol must be supplied", nameof(SubmitParsedOrderCommand.Symbol), "SYMBOL")
                : Validity.Valid);
    }
}

/// <summary>
///     Refuses an order the caller is not permitted to submit.
/// </summary>
internal sealed class SubmitParsedOrderGuard : ICommandGuard<SubmitParsedOrderCommand>
{
    /// <inheritdoc />
    public Task<Verdict> DecideAsync(SubmitParsedOrderCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        message.StagesRun.Add("guard");

        return Task.FromResult(message.IsPermitted
            ? Verdict.Allow
            : Verdict.Deny("not permitted to submit", "NOT_PERMITTED"));
    }
}

/// <summary>
///     Observes how a <see cref="SubmitParsedOrderCommand" /> mediation ended.
/// </summary>
internal sealed class SubmitParsedOrderCompletionHandler : ICommandCompletionHandler<SubmitParsedOrderCommand, string>
{
    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly CompletionRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SubmitParsedOrderCompletionHandler" /> class.
    /// </summary>
    /// <param name="recorder">The recorder shared with the test.</param>
    public SubmitParsedOrderCompletionHandler(CompletionRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <inheritdoc />
    public Task HandleCompletionAsync(
        MessageCompletionContext<SubmitParsedOrderCommand, string> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        _recorder.Observed.Enqueue(("submit-parsed-order", context.AsUntyped()));

        return Task.CompletedTask;
    }
}

/// <summary>
///     A query carrying a raw search string a parser turns into a <see cref="ParsedOrderSearch" />.
/// </summary>
internal sealed class SearchParsedOrdersQuery : IQuery<string>
{
    /// <summary>
    ///     Gets or sets the raw search text, which must be supplied to be well-formed.
    /// </summary>
    public string? QueryText { get; set; }
}

/// <summary>
///     The strongly-typed search a parser produces from a <see cref="SearchParsedOrdersQuery" />.
/// </summary>
internal sealed class ParsedOrderSearch
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ParsedOrderSearch" /> class.
    /// </summary>
    /// <param name="term">The trimmed search term.</param>
    public ParsedOrderSearch(string term)
    {
        Term = term;
    }

    /// <summary>
    ///     Gets the trimmed search term.
    /// </summary>
    public string Term { get; }
}

/// <summary>
///     Parses a <see cref="SearchParsedOrdersQuery" /> into a <see cref="ParsedOrderSearch" />.
/// </summary>
internal sealed class SearchParsedOrdersParser : IQueryParser<SearchParsedOrdersQuery, ParsedOrderSearch>
{
    /// <inheritdoc />
    public Task<ParseResult<ParsedOrderSearch>> ParseAsync(
        SearchParsedOrdersQuery message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult<ParseResult<ParsedOrderSearch>>(
            string.IsNullOrWhiteSpace(message.QueryText)
                ? ParseResult.Invalid<ParsedOrderSearch>("a search term must be supplied", code: "TERM")
                : ParseResult.Valid(new ParsedOrderSearch(message.QueryText.Trim())));
    }
}

/// <summary>
///     Handles a <see cref="SearchParsedOrdersQuery" /> using the parsed search rather than the raw text.
/// </summary>
internal sealed class SearchParsedOrdersHandler : IQueryHandler<SearchParsedOrdersQuery, string>
{
    /// <summary>
    ///     The parsed search the validator-stage parser published for this mediation.
    /// </summary>
    private readonly IParsedMessage<ParsedOrderSearch> _parsed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SearchParsedOrdersHandler" /> class.
    /// </summary>
    /// <param name="parsed">The parsed search the validator-stage parser published for this mediation.</param>
    public SearchParsedOrdersHandler(IParsedMessage<ParsedOrderSearch> parsed)
    {
        _parsed = parsed;
    }

    /// <inheritdoc />
    public Task<string> HandleAsync(SearchParsedOrdersQuery message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult($"found:{_parsed.Value.Term}");
    }
}

/// <summary>
///     An event carrying a raw payload a parser turns into a <see cref="ParsedPlacedOrder" />.
/// </summary>
internal sealed class ParsedOrderPlacedEvent : IEvent
{
    /// <summary>
    ///     Gets or sets the raw payload, which must name an order to be well-formed.
    /// </summary>
    public string? Payload { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }

    /// <summary>
    ///     Gets or sets the order id the handler observed through the parsed slot.
    /// </summary>
    public string? SeenOrderId { get; set; }
}

/// <summary>
///     The strongly-typed order a parser produces from a <see cref="ParsedOrderPlacedEvent" />.
/// </summary>
internal sealed class ParsedPlacedOrder
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ParsedPlacedOrder" /> class.
    /// </summary>
    /// <param name="orderId">The order id named by the event payload.</param>
    public ParsedPlacedOrder(string orderId)
    {
        OrderId = orderId;
    }

    /// <summary>
    ///     Gets the order id named by the event payload.
    /// </summary>
    public string OrderId { get; }
}

/// <summary>
///     Parses a <see cref="ParsedOrderPlacedEvent" /> into a <see cref="ParsedPlacedOrder" />.
/// </summary>
internal sealed class ParsedOrderPlacedParser : IEventParser<ParsedOrderPlacedEvent, ParsedPlacedOrder>
{
    /// <inheritdoc />
    public Task<ParseResult<ParsedPlacedOrder>> ParseAsync(
        ParsedOrderPlacedEvent message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult<ParseResult<ParsedPlacedOrder>>(
            string.IsNullOrWhiteSpace(message.Payload)
                ? ParseResult.Invalid<ParsedPlacedOrder>("the payload must name an order", code: "PAYLOAD")
                : ParseResult.Valid(new ParsedPlacedOrder(message.Payload.Trim())));
    }
}

/// <summary>
///     Handles a <see cref="ParsedOrderPlacedEvent" /> using the parsed order rather than the raw payload.
/// </summary>
internal sealed class ParsedOrderPlacedHandler : IEventHandler<ParsedOrderPlacedEvent>
{
    /// <summary>
    ///     The parsed order the validator-stage parser published for this mediation.
    /// </summary>
    private readonly IParsedMessage<ParsedPlacedOrder> _parsed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ParsedOrderPlacedHandler" /> class.
    /// </summary>
    /// <param name="parsed">The parsed order the validator-stage parser published for this mediation.</param>
    public ParsedOrderPlacedHandler(IParsedMessage<ParsedPlacedOrder> parsed)
    {
        _parsed = parsed;
    }

    /// <inheritdoc />
    public Task HandleAsync(ParsedOrderPlacedEvent message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        message.HandlerRan = true;
        message.SeenOrderId = _parsed.Value.OrderId;

        return Task.CompletedTask;
    }
}

/// <summary>
///     A command whose handler requests a parsed order no parser produces.
/// </summary>
internal sealed class UnparsedOrderCommand : ICommand<string>
{
}

/// <summary>
///     Handles an <see cref="UnparsedOrderCommand" /> while requesting a parsed order no parser produces.
/// </summary>
internal sealed class UnparsedOrderHandler : ICommandHandler<UnparsedOrderCommand, string>
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="UnparsedOrderHandler" /> class.
    /// </summary>
    /// <param name="parsed">The parsed order no registered parser produces.</param>
    public UnparsedOrderHandler(IParsedMessage<ParsedOrder> parsed)
    {
    }

    /// <inheritdoc />
    public Task<string> HandleAsync(UnparsedOrderCommand message, CancellationToken cancellationToken = default)
    {
        return Task.FromResult("unparsed");
    }
}

/// <summary>
///     A second parser for <see cref="SubmitParsedOrderCommand" /> producing <see cref="ParsedOrder" />.
/// </summary>
/// <remarks>
///     Registered alongside <see cref="SubmitParsedOrderParser" /> to prove composition fails when two parsers
///     produce one payload for one message, since the second publish would silently overwrite the first.
/// </remarks>
internal sealed class DuplicateSubmitParsedOrderParser : ICommandParser<SubmitParsedOrderCommand, ParsedOrder>
{
    /// <inheritdoc />
    public Task<ParseResult<ParsedOrder>> ParseAsync(
        SubmitParsedOrderCommand message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult<ParseResult<ParsedOrder>>(ParseResult.Valid(new ParsedOrder("duplicate", 0)));
    }
}

/// <summary>
///     A parsed payload closed over one type argument.
/// </summary>
/// <typeparam name="TValue">The payload value type.</typeparam>
internal sealed class ParsedValue<TValue>
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ParsedValue{TValue}" /> class.
    /// </summary>
    /// <param name="value">The payload value.</param>
    public ParsedValue(TValue value)
    {
        Value = value;
    }

    /// <summary>
    ///     Gets the payload value.
    /// </summary>
    public TValue Value { get; }
}

/// <summary>
///     A command whose handler reads a parsed string payload.
/// </summary>
internal sealed class ParsedStringPayloadCommand : ICommand<string>
{
}

/// <summary>
///     Handles a <see cref="ParsedStringPayloadCommand" /> using its parsed string payload.
/// </summary>
internal sealed class ParsedStringPayloadHandler : ICommandHandler<ParsedStringPayloadCommand, string>
{
    /// <summary>
    ///     The parsed payload the validator-stage parser published for this mediation.
    /// </summary>
    private readonly IParsedMessage<ParsedValue<string>> _parsed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ParsedStringPayloadHandler" /> class.
    /// </summary>
    /// <param name="parsed">The parsed payload the validator-stage parser published for this mediation.</param>
    public ParsedStringPayloadHandler(IParsedMessage<ParsedValue<string>> parsed)
    {
        _parsed = parsed;
    }

    /// <inheritdoc />
    public Task<string> HandleAsync(ParsedStringPayloadCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult(_parsed.Value.Value);
    }
}

/// <summary>
///     Parses a <see cref="ParsedStringPayloadCommand" /> into a string payload.
/// </summary>
internal sealed class ParsedStringPayloadParser : ICommandParser<ParsedStringPayloadCommand, ParsedValue<string>>
{
    /// <inheritdoc />
    public Task<ParseResult<ParsedValue<string>>> ParseAsync(
        ParsedStringPayloadCommand message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult<ParseResult<ParsedValue<string>>>(ParseResult.Valid(new ParsedValue<string>("parsed")));
    }
}

/// <summary>
///     Parses a <see cref="ParsedStringPayloadCommand" /> into an integer payload, a different closed slot.
/// </summary>
internal sealed class ParsedIntPayloadParser : ICommandParser<ParsedStringPayloadCommand, ParsedValue<int>>
{
    /// <inheritdoc />
    public Task<ParseResult<ParsedValue<int>>> ParseAsync(
        ParsedStringPayloadCommand message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult<ParseResult<ParsedValue<int>>>(ParseResult.Valid(new ParsedValue<int>(42)));
    }
}

/// <summary>
///     A command a completion handler observes while requesting a parsed order.
/// </summary>
internal sealed class CompletionObservedCommand : ICommand<string>
{
}

/// <summary>
///     Handles a <see cref="CompletionObservedCommand" /> without reading a parsed payload.
/// </summary>
internal sealed class CompletionObservedHandler : ICommandHandler<CompletionObservedCommand, string>
{
    /// <inheritdoc />
    public Task<string> HandleAsync(CompletionObservedCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult("done");
    }
}

/// <summary>
///     Observes a <see cref="CompletionObservedCommand" /> mediation while requesting its parsed order.
/// </summary>
internal sealed class CompletionParsedHandler : ICommandCompletionHandler<CompletionObservedCommand, string>
{
    /// <summary>
    ///     The parsed order the validator-stage parser published for this mediation.
    /// </summary>
    private readonly IParsedMessage<ParsedOrder> _parsed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="CompletionParsedHandler" /> class.
    /// </summary>
    /// <param name="parsed">The parsed order the validator-stage parser published for this mediation.</param>
    public CompletionParsedHandler(IParsedMessage<ParsedOrder> parsed)
    {
        _parsed = parsed;
    }

    /// <inheritdoc />
    public Task HandleCompletionAsync(
        MessageCompletionContext<CompletionObservedCommand, string> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = _parsed.Value;

        return Task.CompletedTask;
    }
}

/// <summary>
///     Post-handles a <see cref="CompletionObservedCommand" /> while requesting its parsed order.
/// </summary>
internal sealed class PostParsedHandler : ICommandPostHandler<CompletionObservedCommand, string>
{
    /// <summary>
    ///     The parsed order the validator-stage parser published for this mediation.
    /// </summary>
    private readonly IParsedMessage<ParsedOrder> _parsed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostParsedHandler" /> class.
    /// </summary>
    /// <param name="parsed">The parsed order the validator-stage parser published for this mediation.</param>
    public PostParsedHandler(IParsedMessage<ParsedOrder> parsed)
    {
        _parsed = parsed;
    }

    /// <inheritdoc />
    public Task PostHandleAsync(
        CompletionObservedCommand message,
        string? messageResult,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        _ = _parsed.Value;

        return Task.CompletedTask;
    }
}

/// <summary>
///     Error-handles a <see cref="CompletionObservedCommand" /> while requesting its parsed order.
/// </summary>
internal sealed class ErrorParsedHandler : ICommandErrorHandler<CompletionObservedCommand, string>
{
    /// <summary>
    ///     The parsed order the validator-stage parser published for this mediation.
    /// </summary>
    private readonly IParsedMessage<ParsedOrder> _parsed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ErrorParsedHandler" /> class.
    /// </summary>
    /// <param name="parsed">The parsed order the validator-stage parser published for this mediation.</param>
    public ErrorParsedHandler(IParsedMessage<ParsedOrder> parsed)
    {
        _parsed = parsed;
    }

    /// <inheritdoc />
    public Task HandleErrorAsync(
        MessageErrorContext<CompletionObservedCommand, string> context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = _parsed.Value;

        return Task.CompletedTask;
    }
}

/// <summary>
///     The base command a parser registered for the base type also parses for derived commands.
/// </summary>
internal class BaseParsedCommand : ICommand<string>
{
}

/// <summary>
///     Handles a <see cref="BaseParsedCommand" /> without reading a parsed payload.
/// </summary>
internal sealed class BaseParsedCommandHandler : ICommandHandler<BaseParsedCommand, string>
{
    /// <inheritdoc />
    public Task<string> HandleAsync(BaseParsedCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult("base");
    }
}

/// <summary>
///     Parses a <see cref="BaseParsedCommand" /> into a <see cref="ParsedOrder" />.
/// </summary>
internal sealed class BaseParsedCommandParser : ICommandParser<BaseParsedCommand, ParsedOrder>
{
    /// <inheritdoc />
    public Task<ParseResult<ParsedOrder>> ParseAsync(
        BaseParsedCommand message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult<ParseResult<ParsedOrder>>(ParseResult.Valid(new ParsedOrder("base", 1)));
    }
}

/// <summary>
///     A derived command whose handler reads the parsed order the base parser produces.
/// </summary>
internal sealed class DerivedParsedCommand : BaseParsedCommand
{
}

/// <summary>
///     Handles a <see cref="DerivedParsedCommand" /> using the parsed order.
/// </summary>
internal sealed class DerivedParsedHandler : ICommandHandler<DerivedParsedCommand, string>
{
    /// <summary>
    ///     The parsed order the validator-stage parser published for this mediation.
    /// </summary>
    private readonly IParsedMessage<ParsedOrder> _parsed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DerivedParsedHandler" /> class.
    /// </summary>
    /// <param name="parsed">The parsed order the validator-stage parser published for this mediation.</param>
    public DerivedParsedHandler(IParsedMessage<ParsedOrder> parsed)
    {
        _parsed = parsed;
    }

    /// <inheritdoc />
    public Task<string> HandleAsync(DerivedParsedCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult(_parsed.Value.Symbol);
    }
}

/// <summary>
///     A second command whose handler requests a parsed order no parser produces.
/// </summary>
internal sealed class SecondUnparsedCommand : ICommand<string>
{
}

/// <summary>
///     Handles a <see cref="SecondUnparsedCommand" /> while requesting a parsed order no parser produces.
/// </summary>
internal sealed class SecondUnparsedHandler : ICommandHandler<SecondUnparsedCommand, string>
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SecondUnparsedHandler" /> class.
    /// </summary>
    /// <param name="parsed">The parsed order no registered parser produces.</param>
    public SecondUnparsedHandler(IParsedMessage<ParsedOrder> parsed)
    {
    }

    /// <inheritdoc />
    public Task<string> HandleAsync(SecondUnparsedCommand message, CancellationToken cancellationToken = default)
    {
        return Task.FromResult("second-unparsed");
    }
}
