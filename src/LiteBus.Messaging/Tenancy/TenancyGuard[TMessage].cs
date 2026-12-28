using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Tenancy;

namespace LiteBus.Messaging.Tenancy;

/// <summary>
///     Guards a message by enforcing its declared tenancy position against the tenant of the mediation in flight.
/// </summary>
/// <typeparam name="TMessage">The type of message this guard runs for.</typeparam>
/// <remarks>
///     Reads the <see cref="TenancyDeclaration" /> through the shared <see cref="DeclarationGuard{TMessage, TValue}" />
///     lookup: the runtime message type is read, a recorded exemption allows, and a message declaring nothing reaches
///     <see cref="DeclarationGuard{TMessage, TenancyDeclaration}.DecideUndeclaredAsync(TMessage, CancellationToken)" />.
///     A <see cref="TenantRequiredDeclaration" /> denies with <see cref="TenancyRefusalCodes.TenantRequired" /> when the
///     mediation identity has no tenant and with <see cref="TenancyRefusalCodes.Invalid" /> when the tenant is malformed
///     under the registered <see cref="ITenantIdentifierValidator" />. A <see cref="CrossTenantDeclaration" /> and a
///     <see cref="NoTenantDeclaration" /> allow. Registered once as an open generic through <c>UseTenancy</c>; a message
///     declaring nothing is allowed, so pair the guard with <c>RequireDeclaration&lt;TenancyDeclaration&gt;()</c> to fail
///     composition for a message stating no position. Runs at <see cref="HandlerPriorities.Tenancy" />, after the
///     authorization guard at <see cref="HandlerPriorities.Authorization" />.
/// </remarks>
/// <example>
///     <code><![CDATA[
/// registry.AddMessaging(messaging => messaging
///     .UseTenancy()
///     .RequireDeclaration<TenancyDeclaration>());
/// ]]></code>
/// </example>
[HandlerPriority(HandlerPriorities.Tenancy)]
public sealed class TenancyGuard<TMessage> : DeclarationGuard<TMessage, TenancyDeclaration>
    where TMessage : notnull
{
    private readonly IServiceProvider _services;

    /// <summary>
    ///     Creates a tenancy guard reading declarations and resolving the tenant validator from the dispatch scope.
    /// </summary>
    /// <param name="metadataAccessor">Reads the tenancy declaration for the message being mediated.</param>
    /// <param name="services">Dispatch scope the decision resolves the tenant validator from.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="metadataAccessor" /> or <paramref name="services" /> is <see langword="null" />.
    /// </exception>
    public TenancyGuard(IMessageMetadataAccessor metadataAccessor, IServiceProvider services)
        : base(metadataAccessor)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
    }

    /// <summary>
    ///     Decides whether a message carrying a tenancy declaration is permitted to proceed.
    /// </summary>
    /// <param name="declaration">Tenancy declaration read from the message.</param>
    /// <param name="message">Message being mediated.</param>
    /// <param name="cancellationToken">Cancels tenant validation before the decision completes.</param>
    /// <returns>Verdict allowing the message, or denying it with the tenancy refusal code.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="declaration" /> or <paramref name="message" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     A <see cref="TenantRequiredDeclaration" /> is denied with
    ///     <see cref="TenancyRefusalCodes.TenantRequired" /> when the execution identity of the mediation in flight
    ///     has no tenant, and with <see cref="TenancyRefusalCodes.Invalid" /> when the tenant is malformed under the
    ///     registered <see cref="ITenantIdentifierValidator" />. A <see cref="CrossTenantDeclaration" /> and a
    ///     <see cref="NoTenantDeclaration" /> allow.
    /// </remarks>
    protected override Task<Verdict> DecideAsync(
        TenancyDeclaration declaration,
        TMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(message);

        if (declaration is not TenantRequiredDeclaration)
        {
            return Task.FromResult(Verdict.Allow);
        }

        var identity = AmbientExecutionContext.GetCurrentOrDefault()?.Identity ?? ExecutionIdentity.Anonymous;

        if (identity.TenantId is not string tenantId || string.IsNullOrWhiteSpace(tenantId))
        {
            var reason = $"The message '{message.GetType().Name}' requires a tenant, but the current execution has none.";

            return Task.FromResult(Verdict.Deny(reason, TenancyRefusalCodes.TenantRequired));
        }

        return DecideTenantAsync(message, tenantId, cancellationToken);
    }

    /// <summary>
    ///     Decides whether a message declaring no tenancy position is permitted to proceed.
    /// </summary>
    /// <param name="message">Message being mediated.</param>
    /// <param name="cancellationToken">Unused; the verdict allows without waiting.</param>
    /// <returns><see cref="Verdict.Allow" />.</returns>
    /// <remarks>
    ///     Allowed, so an application adopts tenancy declaration by declaration. Pair the guard with a composition
    ///     requirement over <see cref="TenancyDeclaration" /> so this override becomes unreachable once every message
    ///     declares its position.
    /// </remarks>
    protected override Task<Verdict> DecideUndeclaredAsync(TMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult(Verdict.Allow);
    }

    /// <summary>
    ///     Decides whether a tenant-required message running in a tenant is permitted to proceed.
    /// </summary>
    /// <param name="message">The message being mediated.</param>
    /// <param name="tenantId">Non-blank tenant the mediation runs in.</param>
    /// <param name="cancellationToken">Forwarded to the tenant validator; cancels validation still running.</param>
    /// <returns><see cref="Verdict.Allow" />, or a denial verdict when the tenant is malformed.</returns>
    /// <remarks>
    ///     The validator resolves from the dispatch scope at evaluation time, so the decision observes the same
    ///     validator the tenant policies and tenant sources read. With no validator registered, a present tenant is
    ///     accepted.
    /// </remarks>
    private async Task<Verdict> DecideTenantAsync(TMessage message, string tenantId, CancellationToken cancellationToken)
    {
        if (_services.GetService(typeof(ITenantIdentifierValidator)) is ITenantIdentifierValidator validator
            && !await validator.IsValidAsync(tenantId, _services, cancellationToken).ConfigureAwait(false))
        {
            var reason = $"The message '{message.GetType().Name}' runs in tenant '{tenantId}', which is malformed.";

            return Verdict.Deny(reason, TenancyRefusalCodes.Invalid);
        }

        return Verdict.Allow;
    }
}
