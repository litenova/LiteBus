using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs after the handler for <typeparamref name="TQuery" /> has produced its result, with access to that result.
/// </summary>
/// <typeparam name="TQuery">The query type this post-handler runs for.</typeparam>
/// <typeparam name="TQueryResult">The result type the query handler produced.</typeparam>
/// <remarks>
///     Multiple post-handlers may be registered for one query type and run in sequence. A post-handler may replace
///     what the caller receives by writing to <see cref="IExecutionContext.MessageResult" />, and may skip the
///     post-handlers that have not run yet by calling <see cref="IExecutionContext.SuppressPostHandlers" />.
/// </remarks>
public interface IQueryPostHandler<in TQuery, in TQueryResult> : IMessagePostHandler<TQuery, TQueryResult>
    where TQuery : IQuery<TQueryResult>
    where TQueryResult : notnull;
