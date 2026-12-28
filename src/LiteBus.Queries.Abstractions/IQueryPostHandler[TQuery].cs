using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs after the handler for <typeparamref name="TQuery" /> completes.
/// </summary>
/// <typeparam name="TQuery">The query type this post-handler runs for.</typeparam>
/// <remarks>
///     Multiple post-handlers may be registered for one query type and run in sequence after the main handler.
/// </remarks>
public interface IQueryPostHandler<in TQuery> : IMessagePostHandler<TQuery, object> where TQuery : IQuery;
