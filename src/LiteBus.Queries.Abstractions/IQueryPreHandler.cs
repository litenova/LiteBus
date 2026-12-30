using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Runs before the main handler, for any query type.
/// </summary>
/// <remarks>
///     Multiple pre-handlers may be registered and all of them run before each query reaches its main handler.
/// </remarks>
public interface IQueryPreHandler : IMessagePreHandler<IQuery>;
