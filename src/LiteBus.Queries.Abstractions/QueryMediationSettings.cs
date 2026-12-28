using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries.Abstractions;

/// <summary>
///     Per-invocation settings that control how one query mediation runs.
/// </summary>
/// <remarks>
///     Pass these settings to <see cref="IQueryMediator.QueryAsync{TQueryResult}" /> and the other query mediator
///     methods to control routing, context items, execution identity, and cause for that one mediation. They do not
///     change module registration.
/// </remarks>
public sealed class QueryMediationSettings
{
    /// <summary>
    ///     Routing configuration deciding which handlers execute for this mediation.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="QueryRoutingSettings" /> instance.
    /// </value>
    public QueryRoutingSettings Routing { get; init; } = new();

    /// <summary>
    ///     Shared items carried through the pipeline for this mediation, keyed by name.
    /// </summary>
    /// <value>
    ///     Empty dictionary by default. Pipeline stages read and write entries to share state for this mediation
    ///     without changing the query contract.
    /// </value>
    public IDictionary<string, object> Items { get; init; } = new Dictionary<string, object>();

    /// <summary>
    ///     Identity this mediation runs for: calling principal and tenant.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. The mediator then inherits an enclosing mediation's identity or reads
    ///     it from the registered <see cref="IExecutionIdentityProvider" />. Set it when the caller is known only
    ///     here, such as a job running for one tenant.
    /// </value>
    public ExecutionIdentity? Identity { get; init; }

    /// <summary>
    ///     Committed fact that caused this mediation.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, for an application-started or nested mediation. Dispatchers set it
    ///     from envelope fields for a root mediation, and the mediator copies it into the created execution context.
    /// </value>
    public MediationCause? Cause { get; init; }

    /// <summary>
    ///     Creates query mediation settings that run in one tenant.
    /// </summary>
    /// <param name="tenantId">The tenant the mediation runs in, or <see langword="null" /> when the work belongs to no tenant.</param>
    /// <returns>The settings with <see cref="Identity" /> set from <paramref name="tenantId" />; a blank value yields <see cref="ExecutionIdentity.Anonymous" />.</returns>
    public static QueryMediationSettings ForTenant(string? tenantId)
    {
        return new QueryMediationSettings { Identity = ExecutionIdentity.ForTenant(tenantId) };
    }
}
