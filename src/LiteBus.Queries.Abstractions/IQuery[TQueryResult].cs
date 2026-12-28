using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Requests a result of type <typeparamref name="TQueryResult" /> when handled.
/// </summary>
/// <typeparam name="TQueryResult">The result type returned when the query is handled.</typeparam>
/// <remarks>
///     Register exactly one handler for each query type. Handling a query reads data and produces the result; it
///     does not modify system state.
/// </remarks>
public interface IQuery<TQueryResult> : IQuery, IProducesResult<TQueryResult>;
