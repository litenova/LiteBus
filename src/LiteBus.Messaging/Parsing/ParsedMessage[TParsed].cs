using System;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.Parsing;

/// <summary>
///     Scoped carrier that hands a parser's value to the handlers of the active mediation.
/// </summary>
/// <typeparam name="TParsed">The strongly-typed parsed payload type.</typeparam>
/// <remarks>
///     <para>
///         A parser runs in the validator pre-stage, before any handler is constructed, so it cannot hand its value
///         to a handler directly. <see cref="PipelineDispatch" /> stores the value on the ambient
///         execution context under <see cref="ParseResult{TParsed}" /> instead, and this carrier reads it back when
///         a downstream handler takes <see cref="IParsedMessage{TParsed}" /> through its constructor.
///     </para>
///     <para>
///         Registered scoped, so one mediation resolves one instance and a nested mediation resolves its own. Reading
///         <see cref="Value" /> outside a mediation, or in one whose parser did not run, is a wiring error: the
///         startup composition check names the missing parser, and a parser excluded by mediation tags leaves the
///         same empty slot a guard that never ran would.
///     </para>
/// </remarks>
public sealed class ParsedMessage<TParsed> : IParsedMessage<TParsed>
{
    /// <summary>
    ///     The execution context of the mediation in flight, read for the parsed value its parser published.
    /// </summary>
    private readonly IExecutionContext _executionContext;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ParsedMessage{TParsed}" /> class.
    /// </summary>
    /// <param name="executionContext">The execution context of the mediation in flight.</param>
    /// <exception cref="ArgumentNullException"><paramref name="executionContext" /> is <see langword="null" />.</exception>
    public ParsedMessage(IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(executionContext);

        _executionContext = executionContext;
    }

    /// <summary>
    ///     Gets the parsed payload published for the current mediation.
    /// </summary>
    /// <value>The value the registered parser produced from the mediated message.</value>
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
