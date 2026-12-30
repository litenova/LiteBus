using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Carries the message, optional result, and exception observed when an error handler runs.
/// </summary>
public sealed class MessageErrorContext
{
    /// <summary>
    ///     Gets the message that was being mediated when the error occurred.
    /// </summary>
    /// <value>The message instance being mediated; always present.</value>
    public required object Message { get; init; }

    /// <summary>
    ///     Gets the exception that triggered error handling.
    /// </summary>
    /// <value>The exception observed by the pipeline; always present.</value>
    public required Exception Exception { get; init; }

    /// <summary>
    ///     Gets the result produced before the error, when the pipeline produced one.
    /// </summary>
    /// <value><see langword="null" /> when no result was produced before the error.</value>
    public object? MessageResult { get; init; }

    /// <summary>
    ///     Outcome that determines whether the original exception propagates after error handlers run.
    /// </summary>
    /// <value>
    ///     Defaults to <see cref="MessageErrorOutcome.Unhandled" />, which rethrows the original exception unless a handler
    ///     sets <see cref="MessageErrorOutcome.Handled" />.
    /// </value>
    public MessageErrorOutcome Outcome { get; set; } = MessageErrorOutcome.Unhandled;

    /// <summary>
    ///     Result returned to the caller when <see cref="Outcome" /> is
    ///     <see cref="MessageErrorOutcome.Handled" /> and the mediated message has a typed result.
    /// </summary>
    /// <value><see langword="null" /> until an error handler sets a handled result.</value>
    public object? HandledResult { get; set; }

    /// <summary>
    ///     Creates a typed view of the error context for handler implementations.
    /// </summary>
    /// <typeparam name="TMessage">The message type expected by the handler.</typeparam>
    /// <typeparam name="TMessageResult">The result type expected by the handler.</typeparam>
    /// <returns>A typed error context that shares this context's outcome and handled-result state.</returns>
    public MessageErrorContext<TMessage, TMessageResult> AsTyped<TMessage, TMessageResult>()
        where TMessage : notnull
    {
        return new MessageErrorContext<TMessage, TMessageResult>(this);
    }
}
