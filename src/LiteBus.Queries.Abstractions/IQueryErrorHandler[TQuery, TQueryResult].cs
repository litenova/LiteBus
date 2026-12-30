using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs when mediation of <typeparamref name="TQuery" /> raises an unhandled exception.
/// </summary>
/// <typeparam name="TQuery">The query type this handler runs for.</typeparam>
/// <typeparam name="TQueryResult">The result type the query handler produces.</typeparam>
/// <remarks>
///     Set <see cref="MessageErrorContext{TQuery,TQueryResult}.Outcome" /> to handled and
///     <see cref="MessageErrorContext{TQuery,TQueryResult}.HandledResult" /> to a fallback value to suppress the
///     exception and return that value. Otherwise the fault propagates to the caller.
/// </remarks>
public interface IQueryErrorHandler<TQuery, TQueryResult>
    : IMessageErrorHandler<TQuery, TQueryResult>
    where TQuery : IQuery<TQueryResult>;
