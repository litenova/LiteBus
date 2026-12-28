using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs when mediation of <typeparamref name="TQuery" /> ends, whatever the outcome.
/// </summary>
/// <typeparam name="TQuery">The query type this completion handler observes.</typeparam>
/// <remarks>
///     Runs exactly once on every path and cannot change the outcome. Use the result-typed completion handler
///     when the handler needs the result value with its static type.
/// </remarks>
public interface IQueryCompletionHandler<TQuery> : IMessageCompletionHandler<TQuery>
    where TQuery : IQuery;
