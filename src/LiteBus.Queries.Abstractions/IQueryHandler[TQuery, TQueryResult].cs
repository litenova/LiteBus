using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Handles a query of type <typeparamref name="TQuery" /> and returns a result of type
///     <typeparamref name="TQueryResult" />.
/// </summary>
/// <typeparam name="TQuery">The query type this handler handles.</typeparam>
/// <typeparam name="TQueryResult">The result type this handler returns.</typeparam>
/// <remarks>
///     Register exactly one main handler per query type. The handler reads data and returns the result; it does not
///     modify system state.
/// </remarks>
public interface IQueryHandler<in TQuery, TQueryResult> : IAsyncMessageHandler<TQuery, TQueryResult> where TQuery : IQuery<TQueryResult>;
