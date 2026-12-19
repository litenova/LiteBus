using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Loads the context a query handler needs after the validation and pre-handler stages.
/// </summary>
/// <typeparam name="TQuery">The query type.</typeparam>
/// <typeparam name="TContext">The loaded context type.</typeparam>
public interface IQueryContextLoader<in TQuery, TContext> : IMessageContextLoader<TQuery, TContext>
    where TQuery : IQuery
{
}
