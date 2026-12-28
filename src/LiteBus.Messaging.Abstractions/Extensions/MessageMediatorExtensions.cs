using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Provides convenience extension methods for <see cref="IMessageMediator" />.
/// </summary>
public static class MessageMediatorExtensions
{
    /// <summary>
    ///     Asynchronously mediates a message using default settings.
    /// </summary>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>A task representing the asynchronous mediation operation.</returns>
    public static Task MediateAsync(
        this IMessageMediator messageMediator,
        object message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.MediateAsync(message, null, cancellationToken);
    }

    /// <summary>
    ///     Asynchronously mediates a result-producing message using default settings.
    /// </summary>
    /// <typeparam name="TMessageResult">The type of result produced by the message.</typeparam>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>A task containing the result produced by the handler.</returns>
    public static Task<TMessageResult> MediateAsync<TMessageResult>(
        this IMessageMediator messageMediator,
        IProducesResult<TMessageResult> message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.MediateAsync(message, null, cancellationToken);
    }

    /// <summary>
    ///     Asynchronously mediates a tagged message.
    /// </summary>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="tag">The handler routing tag applied to the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>A task representing the asynchronous mediation operation.</returns>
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
    ///     Asynchronously mediates a tagged result-producing message.
    /// </summary>
    /// <typeparam name="TMessageResult">The type of result produced by the message.</typeparam>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="tag">The handler routing tag applied to the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>A task containing the result produced by the handler.</returns>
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
    ///     Asynchronously mediates a message using default settings and returns how the mediation ended instead of
    ///     raising a refusal.
    /// </summary>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>The outcome, and the reason and code when a decision stopped the pipeline.</returns>
    public static Task<MediationResult> TryMediateAsync(
        this IMessageMediator messageMediator,
        object message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.TryMediateAsync(message, null, cancellationToken);
    }

    /// <summary>
    ///     Asynchronously mediates a result-producing message using default settings and returns how the mediation
    ///     ended, carrying the value when one was produced.
    /// </summary>
    /// <typeparam name="TMessageResult">The type of result produced by the message.</typeparam>
    /// <param name="messageMediator">The message mediator used to mediate the message.</param>
    /// <param name="message">The message to mediate.</param>
    /// <param name="cancellationToken">Cancellation token for the mediation.</param>
    /// <returns>The outcome and value, or the reason and code when a decision stopped the pipeline.</returns>
    public static Task<MediationResult<TMessageResult>> TryMediateAsync<TMessageResult>(
        this IMessageMediator messageMediator,
        IProducesResult<TMessageResult> message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.TryMediateAsync(message, null, cancellationToken);
    }

    /// <summary>
    ///     Asynchronously streams the results of a streaming message using default settings.
    /// </summary>
    /// <typeparam name="TMessageResult">The type of elements produced by the stream.</typeparam>
    /// <param name="messageMediator">The message mediator used to stream the message.</param>
    /// <param name="message">The streaming message to mediate.</param>
    /// <param name="cancellationToken">Cancellation token for the stream.</param>
    /// <returns>An async enumerable yielding the elements produced by the stream handler.</returns>
    public static IAsyncEnumerable<TMessageResult> StreamAsync<TMessageResult>(
        this IMessageMediator messageMediator,
        IStreamMessage<TMessageResult> message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.StreamAsync(message, null, cancellationToken);
    }

    /// <summary>
    ///     Asynchronously streams the results of a tagged streaming message.
    /// </summary>
    /// <typeparam name="TMessageResult">The type of elements produced by the stream.</typeparam>
    /// <param name="messageMediator">The message mediator used to stream the message.</param>
    /// <param name="message">The streaming message to mediate.</param>
    /// <param name="tag">The handler routing tag applied to the mediation.</param>
    /// <param name="cancellationToken">Cancellation token for the stream.</param>
    /// <returns>An async enumerable yielding the elements produced by the stream handler.</returns>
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
    ///     Asks the pipeline whether a message would be permitted and well-formed, using default settings.
    /// </summary>
    /// <param name="messageMediator">The message mediator used to evaluate the message.</param>
    /// <param name="message">The message to evaluate.</param>
    /// <param name="cancellationToken">Cancellation token for the evaluation.</param>
    /// <returns>The decision reached by the guard and validator stages.</returns>
    public static Task<MediationDecision> EvaluateAsync(
        this IMessageMediator messageMediator,
        object message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        return messageMediator.EvaluateAsync(message, null, cancellationToken);
    }
}
