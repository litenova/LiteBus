using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Reports how a mediation of <typeparamref name="TMessage" /> ended to completion handlers.
/// </summary>
/// <typeparam name="TMessage">The message type that was mediated.</typeparam>
/// <remarks>
///     Use <see cref="MessageCompletionContext{TMessage,TMessageResult}" /> when the message produces a result and the
///     handler needs it typed.
/// </remarks>
public sealed class MessageCompletionContext<TMessage>
    where TMessage : notnull
{
    private readonly MessageCompletionContext _context;

    /// <summary>
    ///     Creates a typed view over an existing pipeline completion context.
    /// </summary>
    /// <param name="context">The pipeline completion context to wrap.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context" /> is <see langword="null" />.</exception>
    internal MessageCompletionContext(MessageCompletionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <summary>
    ///     Gets the mediated message.
    /// </summary>
    /// <value>The mediated message instance.</value>
    public TMessage Message => (TMessage) _context.Message;

    /// <summary>
    ///     Gets the identity the mediation ran for.
    /// </summary>
    /// <value>The identity the mediation ran for.</value>
    public ExecutionIdentity Identity => _context.Identity;

    /// <summary>
    ///     Gets how the mediation ended.
    /// </summary>
    /// <value>How the mediation ended.</value>
    public MediationOutcome Outcome => _context.Outcome;

    /// <summary>
    ///     Gets the result produced by the pipeline, when one was produced before the mediation ended.
    /// </summary>
    /// <value>
    ///     The produced result, or <see langword="null" /> when none was produced.
    /// </value>
    public object? MessageResult => _context.MessageResult;

    /// <summary>
    ///     Gets the exception that ended the mediation, when one did.
    /// </summary>
    /// <value>
    ///     The exception that ended the mediation, or <see langword="null" /> when none did.
    /// </value>
    public Exception? Exception => _context.Exception;

    /// <summary>
    ///     Gets the reason the decision gave for stopping the pipeline, when it stopped.
    /// </summary>
    /// <value>
    ///     The stopping reason, or <see langword="null" /> when the pipeline did not stop on a decision.
    /// </value>
    public string? Reason => _context.Reason;

    /// <summary>
    ///     Gets the machine-readable code the decision gave for stopping the pipeline, when it stopped.
    /// </summary>
    /// <value>
    ///     The stopping code, or <see langword="null" /> when the pipeline did not stop on a decision or the
    ///     decision supplied no code.
    /// </value>
    public string? Code => _context.Code;

    /// <summary>
    ///     Gets the elapsed time from the start of mediation until the outcome was observed.
    /// </summary>
    /// <value>Time from the start of mediation until the outcome was observed.</value>
    public TimeSpan Duration => _context.Duration;

    /// <summary>
    ///     Gets a value indicating whether the mediation ended because an exception escaped the pipeline.
    /// </summary>
    /// <value><see langword="true" /> when an exception escaped the pipeline; otherwise, <see langword="false" />.</value>
    public bool Faulted => _context.Faulted;

    /// <summary>
    ///     Returns the untyped pipeline context this view wraps.
    /// </summary>
    /// <returns>The underlying <see cref="MessageCompletionContext" />.</returns>
    public MessageCompletionContext AsUntyped()
    {
        return _context;
    }
}
