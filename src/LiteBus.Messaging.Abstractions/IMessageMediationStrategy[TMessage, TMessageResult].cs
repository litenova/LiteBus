using System.Collections.Generic;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Runs the handler pipeline for one message type and produces its result.
/// </summary>
/// <typeparam name="TMessage">The message type to mediate.</typeparam>
/// <typeparam name="TMessageResult">The result type the mediation produces.</typeparam>
/// <remarks>
///     One implementation runs a single main handler; another broadcasts to several handlers. The strategy
///     decides how pre-handlers, main handlers, post-handlers, and error handlers are invoked.
/// </remarks>
public interface IMessageMediationStrategy<in TMessage, out TMessageResult>
    where TMessage : notnull
{
    /// <summary>
    ///     Mediates <paramref name="message" /> and returns the result of type <typeparamref name="TMessageResult" />.
    /// </summary>
    /// <param name="message">The message instance to mediate.</param>
    /// <param name="messageDependencies">
    ///     Handlers for this message type, grouped by pipeline stage.
    /// </param>
    /// <param name="executionContext">
    ///     Execution context for this mediation: cancellation token, shared items, identity, and cause.
    /// </param>
    /// <returns>The result produced by the strategy, of type <typeparamref name="TMessageResult" />.</returns>
    /// <remarks>
    ///     A result that is neither a <see cref="Task" /> nor an <see cref="IAsyncEnumerable{T}" /> counts as
    ///     materialized: its execution and dispatch scopes are disposed before <c>Mediate</c> returns. Do not
    ///     return a <c>ValueTask{TResult}</c> or any other value that is still in flight.
    /// </remarks>
    TMessageResult Mediate(TMessage message, IMessageDependencies messageDependencies, IExecutionContext executionContext);
}
