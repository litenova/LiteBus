using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Extension methods that execute queries and stream query results through <see cref="IQueryMediator" />, with
///     or without one routing tag.
/// </summary>
public static class QueryMediatorExtensions
{
    /// <summary>
    ///     Executes a query through the mediator and returns its result.
    /// </summary>
    /// <typeparam name="TQueryResult">The result type produced by the query.</typeparam>
    /// <param name="queryMediator">The mediator that executes the query.</param>
    /// <param name="query">The query to execute.</param>
    /// <param name="cancellationToken">Cancels the query before the handler completes.</param>
    /// <returns>A task containing the result produced by the handler.</returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="query" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">No registered handler matches <paramref name="query" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MultipleHandlerFoundException">More than one main handler matches <paramref name="query" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard or shortcut denied the query and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Execute a query without settings:
    ///     <code>
    ///         var order = await queryMediator.QueryAsync(new GetOrderSummary(orderId), cancellationToken);
    ///     </code>
    /// </example>
    public static Task<TQueryResult> QueryAsync<TQueryResult>(this IQueryMediator queryMediator,
                                                              IQuery<TQueryResult> query,
                                                              CancellationToken cancellationToken = default)
    {
        return queryMediator.QueryAsync(query, null, cancellationToken);
    }

    /// <summary>
    ///     Streams the results of a query through the mediator.
    /// </summary>
    /// <typeparam name="TQueryResult">The element type yielded by the stream query.</typeparam>
    /// <param name="queryMediator">The mediator that executes the stream query.</param>
    /// <param name="query">The stream query to execute.</param>
    /// <param name="cancellationToken">Cancels stream enumeration.</param>
    /// <returns>A single-enumeration async sequence that yields the query results.</returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="query" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">No registered stream handler matches <paramref name="query" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MultipleHandlerFoundException">More than one stream handler matches <paramref name="query" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard or shortcut denied the query and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Stream a query without settings:
    ///     <code>
    ///         await foreach (var orderId in queryMediator.StreamAsync(new ListOpenOrderIds(), cancellationToken))
    ///         {
    ///             // Process each order id.
    ///         }
    ///     </code>
    /// </example>
    public static IAsyncEnumerable<TQueryResult> StreamAsync<TQueryResult>(this IQueryMediator queryMediator,
                                                                           IStreamQuery<TQueryResult> query,
                                                                           CancellationToken cancellationToken = default)
    {
        return queryMediator.StreamAsync(query, null, cancellationToken);
    }

    /// <summary>
    ///     Executes a query through the handlers that carry <paramref name="tag" /> and returns its result.
    /// </summary>
    /// <typeparam name="TQueryResult">The result type produced by the query.</typeparam>
    /// <param name="queryMediator">The mediator that executes the query.</param>
    /// <param name="query">The query to execute.</param>
    /// <param name="tag">The routing tag for this execution; only handlers carrying the tag run.</param>
    /// <param name="cancellationToken">Cancels the query before the handler completes.</param>
    /// <returns>A task containing the result produced by the handler.</returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="query" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">No handler carrying <paramref name="tag" /> matches <paramref name="query" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MultipleHandlerFoundException">More than one main handler carrying <paramref name="tag" /> matches <paramref name="query" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard or shortcut denied the query and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Execute a query with one routing tag:
    ///     <code>
    ///         var order = await queryMediator.QueryAsync(new GetOrderSummary(orderId), "Billing", cancellationToken);
    ///     </code>
    /// </example>
    public static Task<TQueryResult> QueryAsync<TQueryResult>(this IQueryMediator queryMediator,
                                                              IQuery<TQueryResult> query,
                                                              string tag,
                                                              CancellationToken cancellationToken = default)
    {
        return queryMediator.QueryAsync(query,
            new QueryMediationSettings
            {
                Routing = new QueryRoutingSettings
                {
                    Tags = [tag]
                }
            },
            cancellationToken);
    }

    /// <summary>
    ///     Streams the results of a query through the handlers that carry <paramref name="tag" />.
    /// </summary>
    /// <typeparam name="TQueryResult">The element type yielded by the stream query.</typeparam>
    /// <param name="queryMediator">The mediator that executes the stream query.</param>
    /// <param name="query">The stream query to execute.</param>
    /// <param name="tag">The routing tag for this execution; only handlers carrying the tag run.</param>
    /// <param name="cancellationToken">Cancels stream enumeration.</param>
    /// <returns>A single-enumeration async sequence that yields the query results.</returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="query" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">No stream handler carrying <paramref name="tag" /> matches <paramref name="query" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MultipleHandlerFoundException">More than one stream handler carrying <paramref name="tag" /> matches <paramref name="query" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard or shortcut denied the query and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Stream a query with one routing tag:
    ///     <code>
    ///         await foreach (var orderId in queryMediator.StreamAsync(new ListOpenOrderIds(), "Billing", cancellationToken))
    ///         {
    ///             // Process each order id.
    ///         }
    ///     </code>
    /// </example>
    public static IAsyncEnumerable<TQueryResult> StreamAsync<TQueryResult>(this IQueryMediator queryMediator,
                                                                           IStreamQuery<TQueryResult> query,
                                                                           string tag,
                                                                           CancellationToken cancellationToken = default)
    {
        return queryMediator.StreamAsync(query,
            new QueryMediationSettings
            {
                Routing = new QueryRoutingSettings
                {
                    Tags = [tag]
                }
            },
            cancellationToken);
    }
}
