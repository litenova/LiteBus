using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Routes queries to their registered handler and runs the query mediation pipeline.
/// </summary>
/// <remarks>
///     For each query, the pipeline runs guards, validators, shortcuts, pre-handlers, context loaders, the main
///     handler, post-handlers, error handlers on unhandled faults, and completion handlers. Each query type must
///     have exactly one main handler.
/// </remarks>
/// <example>
///     Read an order and stream its lines:
///     <code>
///         OrderDetails details = await mediator.QueryAsync(new GetOrderDetails(orderId));
///         await foreach (OrderLine line in mediator.StreamAsync(new ListOrderLines(orderId)))
///         {
///             Console.WriteLine(line.Sku);
///         }
///     </code>
/// </example>
public interface IQueryMediator
{
    /// <summary>
    ///     Executes <paramref name="query" /> through its registered handler and returns the result.
    /// </summary>
    /// <typeparam name="TQueryResult">The result type the query handler produces.</typeparam>
    /// <param name="query">The query to execute.</param>
    /// <param name="queryMediationSettings">Optional routing, context items, execution identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels execution before the handler completes.</param>
    /// <returns>A task containing the result produced by the handler or an answering shortcut.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="query" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="query" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard or shortcut denied the query and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <remarks>
    ///     The query runs through the full pipeline, including pre-handlers, post-handlers, and error handlers on
    ///     unhandled faults. Use <see cref="TryQueryAsync{TQueryResult}" /> to branch on a refusal instead of catching
    ///     <see cref="LiteBusMessageDeniedException" /> or <see cref="LiteBusMessageInvalidException" />.
    /// </remarks>
    Task<TQueryResult> QueryAsync<TQueryResult>(IQuery<TQueryResult> query,
                                                QueryMediationSettings? queryMediationSettings = null,
                                                CancellationToken cancellationToken = default);

    /// <summary>
    ///     Streams results for <paramref name="query" /> through its registered stream handler.
    /// </summary>
    /// <typeparam name="TQueryResult">The element type yielded by the stream handler.</typeparam>
    /// <param name="query">The stream query to execute.</param>
    /// <param name="queryMediationSettings">Optional routing, context items, execution identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels stream enumeration.</param>
    /// <returns>A single-enumeration <see cref="IAsyncEnumerable{TQueryResult}" /> that keeps the dispatch scope alive until disposed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered stream handler matches <paramref name="query" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one stream handler matches <paramref name="query" />.</exception>
    /// <remarks>
    ///     The returned sequence may be enumerated only once; a second <c>GetAsyncEnumerator</c> call throws
    ///     <see cref="InvalidOperationException" />. The dispatch scope is created lazily on first resolution and
    ///     disposed when enumeration ends or the enumerator is disposed. A stream that is never enumerated, or is
    ///     abandoned before the first move, keeps the ambient context and every scoped handler until collection.
    /// </remarks>
    IAsyncEnumerable<TQueryResult> StreamAsync<TQueryResult>(IStreamQuery<TQueryResult> query,
                                                             QueryMediationSettings? queryMediationSettings = null,
                                                             CancellationToken cancellationToken = default);

    /// <summary>
    ///     Executes <paramref name="query" /> and returns how the mediation ended instead of raising a refusal.
    /// </summary>
    /// <typeparam name="TQueryResult">The result type the query handler produces.</typeparam>
    /// <param name="query">The query to execute.</param>
    /// <param name="queryMediationSettings">Optional routing, context items, execution identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels execution before the handler completes.</param>
    /// <returns>The mediation outcome and the value on success, or the refusal reason and code when a decision stopped the pipeline.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="query" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="query" />.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <remarks>
    ///     Returns a refusal as a value instead of throwing <see cref="LiteBusMessageDeniedException" /> or
    ///     <see cref="LiteBusMessageInvalidException" />. Faults still throw; they are not refusals.
    /// </remarks>
    Task<MediationResult<TQueryResult>> TryQueryAsync<TQueryResult>(
        IQuery<TQueryResult> query,
        QueryMediationSettings? queryMediationSettings = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Determines whether <paramref name="query" /> would be permitted and well-formed, without executing it.
    /// </summary>
    /// <param name="query">The query to evaluate.</param>
    /// <param name="queryMediationSettings">Optional routing, context items, execution identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels evaluation before all decision stages complete.</param>
    /// <returns>The decision the guard and validator stages reached.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     Runs guards and validators only. Shortcuts, pre-handlers, context loaders, main handlers, post-handlers,
    ///     completion handlers, and audit capture do not run, so nothing is claimed, cached, or acted on.
    /// </remarks>
    Task<MediationDecision> EvaluateAsync(
        IQuery query,
        QueryMediationSettings? queryMediationSettings = null,
        CancellationToken cancellationToken = default);
}
