using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Mediates messages through <see cref="IMessageMediator" /> with default settings or a single routing tag.
/// </summary>
/// <example>
///     Mediate a command with default settings:
///     <code>
///         await mediator.MediateAsync(new ChargePaymentCommand(orderId, total));
///     </code>
/// </example>
public static class MessageMediatorExtensions
{
    /// <summary>
    ///     Mediates a message with default settings.
    /// </summary>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="cancellationToken">Cancels mediation before the handler completes.</param>
    /// <returns>A task that completes when the mediation pipeline finishes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard or shortcut denied the message and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    public static Task MediateAsync(
        this IMessageMediator messageMediator,
        object message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.MediateAsync(message, null, cancellationToken);
    }

    /// <summary>
    ///     Mediates a result-producing message with default settings and returns its result.
    /// </summary>
    /// <typeparam name="TMessageResult">The result type produced by the message handler.</typeparam>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="cancellationToken">Cancels mediation before the handler completes.</param>
    /// <returns>A task containing the result produced by the handler.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard or shortcut denied the message and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    public static Task<TMessageResult> MediateAsync<TMessageResult>(
        this IMessageMediator messageMediator,
        IProducesResult<TMessageResult> message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.MediateAsync(message, null, cancellationToken);
    }

    /// <summary>
    ///     Mediates a message with one routing tag.
    /// </summary>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="tag">The handler routing tag applied to the mediation.</param>
    /// <param name="cancellationToken">Cancels mediation before the handler completes.</param>
    /// <returns>A task that completes when the mediation pipeline finishes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard or shortcut denied the message and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    public static Task MediateAsync(
        this IMessageMediator messageMediator,
        object message,
        string tag,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.MediateAsync(
            message,
            new MessageMediationSettings
            {
                Routing = new MessageRoutingSettings
                {
                    Tags = [tag]
                }
            },
            cancellationToken);
    }

    /// <summary>
    ///     Mediates a tagged result-producing message and returns its result.
    /// </summary>
    /// <typeparam name="TMessageResult">The result type produced by the message handler.</typeparam>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="tag">The handler routing tag applied to the mediation.</param>
    /// <param name="cancellationToken">Cancels mediation before the handler completes.</param>
    /// <returns>A task containing the result produced by the handler.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard or shortcut denied the message and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    public static Task<TMessageResult> MediateAsync<TMessageResult>(
        this IMessageMediator messageMediator,
        IProducesResult<TMessageResult> message,
        string tag,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.MediateAsync(
            message,
            new MessageMediationSettings
            {
                Routing = new MessageRoutingSettings
                {
                    Tags = [tag]
                }
            },
            cancellationToken);
    }

    /// <summary>
    ///     Mediates a message with default settings and returns how it ended instead of raising a refusal.
    /// </summary>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="cancellationToken">Cancels mediation before the handler completes.</param>
    /// <returns>The outcome, and the reason and code when a decision stopped the pipeline.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    public static Task<MediationResult> TryMediateAsync(
        this IMessageMediator messageMediator,
        object message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.TryMediateAsync(message, null, cancellationToken);
    }

    /// <summary>
    ///     Mediates a result-producing message with default settings and returns how it ended, carrying the value
    ///     when one was produced.
    /// </summary>
    /// <typeparam name="TMessageResult">The result type produced by the message handler.</typeparam>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="cancellationToken">Cancels mediation before the handler completes.</param>
    /// <returns>The outcome and value, or the reason and code when a decision stopped the pipeline.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    public static Task<MediationResult<TMessageResult>> TryMediateAsync<TMessageResult>(
        this IMessageMediator messageMediator,
        IProducesResult<TMessageResult> message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.TryMediateAsync(message, null, cancellationToken);
    }

    /// <summary>
    ///     Streams results for a message through a single registered stream handler with default settings.
    /// </summary>
    /// <typeparam name="TMessageResult">The element type yielded by the stream handler.</typeparam>
    /// <param name="messageMediator">The message mediator used to stream the message.</param>
    /// <param name="message">The streaming message to mediate.</param>
    /// <param name="cancellationToken">Cancels stream enumeration.</param>
    /// <returns>A single-enumeration <see cref="IAsyncEnumerable{T}" /> that keeps the dispatch scope alive until disposed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered stream handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one stream handler matches <paramref name="message" />.</exception>
    public static IAsyncEnumerable<TMessageResult> StreamAsync<TMessageResult>(
        this IMessageMediator messageMediator,
        IStreamMessage<TMessageResult> message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.StreamAsync(message, null, cancellationToken);
    }

    /// <summary>
    ///     Streams results for a message through a single registered stream handler with one routing tag.
    /// </summary>
    /// <typeparam name="TMessageResult">The element type yielded by the stream handler.</typeparam>
    /// <param name="messageMediator">The message mediator used to stream the message.</param>
    /// <param name="message">The streaming message to mediate.</param>
    /// <param name="tag">The handler routing tag applied to the mediation.</param>
    /// <param name="cancellationToken">Cancels stream enumeration.</param>
    /// <returns>A single-enumeration <see cref="IAsyncEnumerable{T}" /> that keeps the dispatch scope alive until disposed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered stream handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one stream handler matches <paramref name="message" />.</exception>
    public static IAsyncEnumerable<TMessageResult> StreamAsync<TMessageResult>(
        this IMessageMediator messageMediator,
        IStreamMessage<TMessageResult> message,
        string tag,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.StreamAsync(
            message,
            new MessageMediationSettings
            {
                Routing = new MessageRoutingSettings
                {
                    Tags = [tag]
                }
            },
            cancellationToken);
    }

    /// <summary>
    ///     Evaluates a message with default settings and returns the guard and validator decision.
    /// </summary>
    /// <param name="messageMediator">The message mediator used to evaluate the message.</param>
    /// <param name="message">The message to evaluate.</param>
    /// <param name="cancellationToken">Cancels evaluation before all decision stages complete.</param>
    /// <returns>The decision reached by the guard and validator stages.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    public static Task<MediationDecision> EvaluateAsync(
        this IMessageMediator messageMediator,
        object message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.EvaluateAsync(message, null, cancellationToken);
    }
}
