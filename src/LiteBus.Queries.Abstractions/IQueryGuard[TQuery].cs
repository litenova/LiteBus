using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Decides whether a query of type <typeparamref name="TQuery" /> is permitted to run.
/// </summary>
/// <typeparam name="TQuery">The query type this guard runs for.</typeparam>
/// <remarks>
///     A refusal owes the caller no result value, so this contract fits every query, including a stream query. The
///     mediation reports <see cref="MediationOutcome.Denied" /> and, with no refusal mapper, throws
///     <see cref="LiteBusMessageDeniedException" />. Guards run before shortcuts, so a cached answer from
///     <see cref="IQueryShortcut{TQuery,TQueryResult}" /> cannot reach a caller a guard would refuse.
/// </remarks>
public interface IQueryGuard<in TQuery> : IMessageGuard<TQuery>
    where TQuery : IQuery;
