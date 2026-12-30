using System;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.Parsing;

/// <summary>
///     Scoped carrier that hands a parser's value to the handlers of the active mediation.
/// </summary>
/// <typeparam name="TParsed">Parsed payload type produced by the parser.</typeparam>
/// <remarks>
///     A parser runs before any handler is constructed, so <see cref="PipelineDispatch" /> stores its value on the
///     ambient execution context under <see cref="ParseResult{TParsed}" />, and this carrier reads it back when a
///     handler takes <see cref="IParsedMessage{TParsed}" /> through its constructor. Registered scoped, so one
///     mediation resolves one instance and a nested mediation resolves its own. Reading <see cref="Value" /> outside
///     a mediation, or in one whose parser did not run, throws <see cref="HandleContextDataNotFoundException" />.
/// </remarks>
public sealed class ParsedMessage<TParsed> : IParsedMessage<TParsed>
{
    private readonly IExecutionContext _executionContext;

    /// <summary>
    ///     Creates a carrier reading the parsed payload from the mediation in flight.
    /// </summary>
    /// <param name="executionContext">Execution context of the mediation in flight.</param>
    /// <exception cref="ArgumentNullException"><paramref name="executionContext" /> is <see langword="null" />.</exception>
    public ParsedMessage(IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(executionContext);

        _executionContext = executionContext;
    }

    /// <summary>
    ///     Parsed payload published for the current mediation.
    /// </summary>
    /// <value>Value the registered parser produced from the mediated message.</value>
    /// <exception cref="HandleContextDataNotFoundException">
    ///     No parser published a value for this mediation. A handler reaches this when no
    ///     <see cref="IMessageParser{TMessage, TParsed}" /> is registered for its message, when registration was
    ///     skipped by mediation tags, or when the carrier is resolved outside any mediation.
    /// </exception>
    public TParsed Value
    {
        get
        {
            if (_executionContext.Data.TryGet<ParseResult<TParsed>>(out var stored)
                && stored is ParseResult<TParsed>.Valid valid)
            {
                return valid.Value;
            }

            throw new HandleContextDataNotFoundException(typeof(IParsedMessage<TParsed>));
        }
    }
}
