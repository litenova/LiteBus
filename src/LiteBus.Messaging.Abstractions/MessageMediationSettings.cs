using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Holds the settings for one direct mediation through <see cref="IMessageMediator" />.
/// </summary>
/// <remarks>
///     Mirrors the semantic axis settings so callers need not construct a low-level
///     <see cref="MessageMediationRequest{TMessage, TMessageResult}" />.
/// </remarks>
public sealed class MessageMediationSettings
{
    /// <summary>
    ///     Routing configuration deciding which handlers execute for this mediation.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="MessageRoutingSettings" /> instance.
    /// </value>
    public MessageRoutingSettings Routing { get; init; } = new();

    /// <summary>
    ///     Shared items carried through the pipeline for this mediation, keyed by name.
    /// </summary>
    /// <value>
    ///     Empty dictionary by default. Pipeline stages read and write entries without changing the
    ///     message contract.
    /// </value>
    public IDictionary<string, object> Items { get; } = new Dictionary<string, object>();

    /// <summary>
    ///     Identity this mediation runs for: calling principal and tenant.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. The mediator then inherits an enclosing mediation's
    ///     identity or reads it from the registered <see cref="IExecutionIdentityProvider" />. Set it
    ///     when the caller is known only here, such as a job running for one tenant.
    /// </value>
    public ExecutionIdentity? Identity { get; init; }

    /// <summary>
    ///     Committed fact that caused this mediation.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, for an application-started or nested mediation.
    ///     Dispatchers set it from envelope fields for a root mediation, and the mediator copies it
    ///     into the execution context.
    /// </value>
    public MediationCause? Cause { get; init; }

    /// <summary>
    ///     Creates message mediation settings that run in one tenant.
    /// </summary>
    /// <param name="tenantId">The tenant the mediation runs in, or <see langword="null" /> when the work belongs to no tenant.</param>
    /// <returns>
    ///     The settings with <see cref="Identity" /> set from <paramref name="tenantId" />; a blank value yields
    ///     <see cref="ExecutionIdentity.Anonymous" />.
    /// </returns>
    public static MessageMediationSettings ForTenant(string? tenantId)
    {
        return new MessageMediationSettings { Identity = ExecutionIdentity.ForTenant(tenantId) };
    }
}
