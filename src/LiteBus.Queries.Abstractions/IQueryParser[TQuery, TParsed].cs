using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Validates and parses a query into a strongly-typed representation during the Validation pre-stage.
/// </summary>
/// <typeparam name="TQuery">The query type.</typeparam>
/// <typeparam name="TParsed">The parsed query payload type.</typeparam>
public interface IQueryParser<in TQuery, TParsed> : IMessageParser<TQuery, TParsed>
    where TQuery : IQuery
{
}
