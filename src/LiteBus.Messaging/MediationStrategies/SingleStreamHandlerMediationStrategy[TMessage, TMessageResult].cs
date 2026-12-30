using System;
using System.Collections.Generic;
using System.Threading;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.MediationStrategies;

/// <summary>
///     Mediates a message by invoking a single stream handler and yielding what it produces.
/// </summary>
/// <typeparam name="TMessage">Message type whose stream handler runs.</typeparam>
/// <typeparam name="TMessageResult">Item type yielded by the stream handler.</typeparam>
/// <remarks>
///     Work starts at enumeration, not at the <c>Mediate</c> call: faults surface from <c>MoveNextAsync</c> and the
///     completion stage fires when the enumerator is disposed. A caller who never enumerates produces no completion
///     record. Faults while acquiring the handler stream, acquiring an enumerator, advancing one, and running
///     post-handlers route to the error stage; a refusal mapper stream runs through the same runner. A fault the
///     recoverable filter excludes bypasses the error stage but is still recorded before completion runs. The returned
///     stream links the token supplied to <c>GetAsyncEnumerator</c> with the token captured at mediation time.
/// </remarks>
public sealed class SingleStreamHandlerMediationStrategy<TMessage, TMessageResult> :
    IMessageMediationStrategy<TMessage, IAsyncEnumerable<TMessageResult>>
    where TMessage : notnull
{
    private readonly CancellationToken _cancellationToken;

    /// <summary>
    ///     Creates a stream strategy linked to the enumeration cancellation token.
    /// </summary>
    /// <param name="cancellationToken">Token linked to enumeration cancellation for streams this strategy produces.</param>
    public SingleStreamHandlerMediationStrategy(CancellationToken cancellationToken)
    {
        _cancellationToken = cancellationToken;
    }

    /// <summary>
    ///     Returns a stream that runs pre-stages, the single stream handler, and post-handlers during enumeration.
    /// </summary>
    /// <param name="message">Streaming message being mediated.</param>
    /// <param name="messageDependencies">Resolved pipeline dependencies for the message type, including pre-stage, post, error, and completion handlers.</param>
    /// <param name="executionContext">Execution context carrying cancellation, identity, and shared mediation data.</param>
    /// <returns>Sequence produced by the stream handler; handler work starts when the sequence is enumerated.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="message" />, <paramref name="messageDependencies" />, or <paramref name="executionContext" />
    ///     is <see langword="null" />.
    /// </exception>
    /// <exception cref="NoHandlerFoundException">No registered stream handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one stream handler matches <paramref name="message" />.</exception>
    public IAsyncEnumerable<TMessageResult> Mediate(
        TMessage message,
        IMessageDependencies messageDependencies,
        IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(messageDependencies);
        ArgumentNullException.ThrowIfNull(executionContext);

        return new SingleStreamHandlerMediationEnumerable<TMessage, TMessageResult>(
            message,
            messageDependencies,
            executionContext,
            _cancellationToken);
    }
}
