using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Requests a stream of results of type <typeparamref name="TQueryResult" /> when handled.
/// </summary>
/// <typeparam name="TQueryResult">The element type yielded when the query is handled.</typeparam>
/// <remarks>
///     Register exactly one stream handler for each stream query type and execute the query through
///     <c>StreamAsync</c> on <see cref="IQueryMediator" />.
/// </remarks>
public interface IStreamQuery<out TQueryResult> : IQuery, IStreamMessage<TQueryResult>;
