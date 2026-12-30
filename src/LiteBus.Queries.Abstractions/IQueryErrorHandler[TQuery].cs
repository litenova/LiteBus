using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs when mediation of <typeparamref name="TQuery" /> raises an unhandled exception.
/// </summary>
/// <typeparam name="TQuery">The query type this handler runs for.</typeparam>
/// <remarks>
///     Runs for faults in pre-handlers, the main handler, and post-handlers for this query type. Set the outcome
///     to handled and supply a fallback result to suppress the exception; otherwise the fault propagates.
/// </remarks>
public interface IQueryErrorHandler<TQuery> : IMessageErrorHandler<TQuery, object> where TQuery : IQuery;
