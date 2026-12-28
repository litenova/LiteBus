using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Typed view of a <see cref="MessageErrorContext" /> that shares mutable outcome state with the pipeline.
/// </summary>
/// <typeparam name="TMessage">The message type that was being mediated when the error occurred.</typeparam>
/// <typeparam name="TMessageResult">The result type the message produces.</typeparam>
public sealed class MessageErrorContext<TMessage, TMessageResult>
    where TMessage : notnull
{
    private readonly MessageErrorContext _context;

    /// <summary>
    ///     Wraps a pipeline error context as a typed view.
    /// </summary>
    /// <param name="context">The pipeline error context to wrap.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context" /> is <see langword="null" />.</exception>
    internal MessageErrorContext(MessageErrorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <summary>
    ///     Gets the message that was being mediated when the error occurred.
    /// </summary>
    /// <value>The typed message from the shared pipeline context.</value>
    public TMessage Message => (TMessage) _context.Message;

    /// <summary>
    ///     Gets the exception that triggered error handling.
    /// </summary>
    /// <value>The exception from the shared pipeline context.</value>
    public Exception Exception => _context.Exception;

    /// <summary>
    ///     Gets the result produced before the error, when the pipeline produced one.
    /// </summary>
    /// <value>The typed result from the shared pipeline context, or <see langword="null" /> when that context carries no result.</value>
    public TMessageResult? MessageResult => _context.MessageResult is null
        ? default
        : (TMessageResult) _context.MessageResult;

    /// <summary>
    ///     Outcome that determines whether the pipeline suppresses the original exception.
    /// </summary>
    /// <value>The outcome shared with the pipeline context. Default is <see cref="MessageErrorOutcome.Unhandled" />.</value>
    public MessageErrorOutcome Outcome
    {
        get => _context.Outcome;
        set => _context.Outcome = value;
    }

    /// <summary>
    ///     Fallback result returned when <see cref="Outcome" /> is
    ///     <see cref="MessageErrorOutcome.Handled" />.
    /// </summary>
    /// <value><see langword="null" /> until a handler sets a handled result.</value>
    public TMessageResult? HandledResult
    {
        get => _context.HandledResult is null ? default : (TMessageResult) _context.HandledResult;
        set => _context.HandledResult = value;
    }
}
