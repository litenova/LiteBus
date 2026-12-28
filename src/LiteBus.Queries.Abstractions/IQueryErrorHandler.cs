using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs when a query mediation raises an unhandled exception, for any query type.
/// </summary>
/// <remarks>
///     Runs for faults in pre-handlers, the main handler, and post-handlers. Set the outcome to handled and supply
///     a fallback result to suppress the exception; otherwise the fault propagates. Multiple handlers may run for
///     one fault.
/// </remarks>
public interface IQueryErrorHandler : IMessageErrorHandler<IQuery, object>;
