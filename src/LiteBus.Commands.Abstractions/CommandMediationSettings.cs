using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Per-invocation settings for command mediation: routing, items, identity, and cause.
/// </summary>
/// <remarks>
///     Pass an instance to <see cref="ICommandMediator" /> send methods to control routing, share pipeline
///     state, or set the execution identity for one mediation. Each send creates its own execution context from
///     these settings.
/// </remarks>
public sealed class CommandMediationSettings
{
    /// <summary>
    ///     Gets the command routing that decides which handlers participate in the mediation.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="CommandRoutingSettings" /> instance. With default routing, every
    ///     registered handler is considered.
    /// </value>
    public CommandRoutingSettings Routing { get; init; } = new();

    /// <summary>
    ///     Gets the pipeline items shared by stages of this mediation.
    /// </summary>
    /// <value>
    ///     Empty by default. The dictionary is created once per settings instance and is not shared with other
    ///     mediations.
    /// </value>
    /// <remarks>
    ///     Pre-handlers, post-handlers, and validators read and write items to coordinate one mediation without
    ///     changing the command contract.
    /// </remarks>
    public IDictionary<string, object> Items { get; } = new Dictionary<string, object>();

    /// <summary>
    ///     Gets the identity the mediation runs for: the calling principal and the tenant.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. The mediator inherits the identity of an enclosing mediation or
    ///     reads it from the registered <see cref="IExecutionIdentityProvider" />.
    /// </value>
    /// <remarks>
    ///     Set it when the caller is known only here, such as a job that runs on behalf of one tenant.
    /// </remarks>
    public ExecutionIdentity? Identity { get; init; }

    /// <summary>
    ///     Gets the committed fact that caused this mediation, or <see langword="null" /> for an application-started
    ///     or nested mediation.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, when the application starts the mediation.
    /// </value>
    /// <remarks>
    ///     Dispatchers set it from envelope fields when a boundary starts a root mediation, and the mediator copies
    ///     it into the created execution context.
    /// </remarks>
    public MediationCause? Cause { get; init; }

    /// <summary>
    ///     Creates command mediation settings that run in one tenant.
    /// </summary>
    /// <param name="tenantId">The tenant the mediation runs in, or <see langword="null" /> when the work belongs to no tenant.</param>
    /// <returns>The settings with <see cref="Identity" /> set from <paramref name="tenantId" />; a blank value yields <see cref="ExecutionIdentity.Anonymous" />.</returns>
    public static CommandMediationSettings ForTenant(string? tenantId)
    {
        return new CommandMediationSettings { Identity = ExecutionIdentity.ForTenant(tenantId) };
    }
}
