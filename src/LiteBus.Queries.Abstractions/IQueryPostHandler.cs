using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs after the main handler completes, for any query type.
/// </summary>
/// <remarks>
///     Multiple post-handlers may be registered and all of them run after each query. A post-handler may replace
///     what the caller receives by writing to <see cref="IExecutionContext.MessageResult" />, and may skip the
///     post-handlers that have not run yet by calling <see cref="IExecutionContext.SuppressPostHandlers" />.
/// </remarks>
public interface IQueryPostHandler : IMessagePostHandler<IQuery, object>;
