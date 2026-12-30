using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs when mediation of <typeparamref name="TQuery" /> ends and receives the typed result when one was produced.
/// </summary>
/// <typeparam name="TQuery">The query type this completion handler observes.</typeparam>
/// <typeparam name="TQueryResult">The result type produced by <typeparamref name="TQuery" />.</typeparam>
/// <remarks>
///     Runs exactly once on every path and cannot change the outcome. The result is present only on paths that
///     produced one; <see cref="MessageCompletionContext{TQuery,TQueryResult}.HasResult" /> reports whether it
///     is available.
/// </remarks>
public interface IQueryCompletionHandler<TQuery, TQueryResult> : IMessageCompletionHandler<TQuery, TQueryResult>
    where TQuery : IQuery<TQueryResult>;
