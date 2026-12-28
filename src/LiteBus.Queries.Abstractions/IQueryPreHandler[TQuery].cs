using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs before the main handler for <typeparamref name="TQuery" />.
/// </summary>
/// <typeparam name="TQuery">The query type this pre-handler runs for.</typeparam>
/// <remarks>
///     Multiple pre-handlers may be registered for one query type and run in sequence before the main handler.
/// </remarks>
public interface IQueryPreHandler<in TQuery> : IMessagePreHandler<TQuery> where TQuery : IQuery;
