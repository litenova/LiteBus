using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Handles a stream query of type <typeparamref name="TQuery" /> and yields results of type
///     <typeparamref name="TQueryResult" />.
/// </summary>
/// <typeparam name="TQuery">The stream query type this handler handles.</typeparam>
/// <typeparam name="TQueryResult">The element type yielded by this handler.</typeparam>
/// <remarks>
///     Register exactly one main handler per stream query type. The handler reads data and yields each result in
///     order; it does not modify system state.
/// </remarks>
public interface IStreamQueryHandler<in TQuery, out TQueryResult> : IStreamMessageHandler<TQuery, TQueryResult> where TQuery : IStreamQuery<TQueryResult>;
