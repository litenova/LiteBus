using System;

namespace LiteBus.Messaging.Abstractions.Tenancy;

/// <summary>
///     Declares that a message runs across tenants under a stated reason, such as a retention or integrity job.
/// </summary>
/// <remarks>
///     Create through <c>TenancyDeclaration.CrossTenant(reason)</c> or the <c>CrossTenantAttribute</c>.
/// </remarks>
public sealed record CrossTenantDeclaration : TenancyDeclaration
{
    /// <summary>
    ///     Creates a cross-tenant declaration with the reason the message may act across tenants.
    /// </summary>
    /// <param name="reason">Why the message may act across tenants.</param>
    /// <exception cref="ArgumentException"><paramref name="reason" /> is null or whitespace.</exception>
    public CrossTenantDeclaration(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    /// <inheritdoc />
    public override bool RequiresTenant => false;

    /// <summary>
    ///     Gets the reason the message may act across tenants.
    /// </summary>
    public string Reason { get; init; }
}
