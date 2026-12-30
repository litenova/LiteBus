using System;

namespace LiteBus.Messaging.Abstractions.Tenancy;

/// <summary>
///     Declares that a message belongs to no tenant, such as sign-in or a system-wide health probe.
/// </summary>
/// <remarks>
///     Create through <c>TenancyDeclaration.None(reason)</c> or the <c>NoTenantAttribute</c>.
/// </remarks>
public sealed record NoTenantDeclaration : TenancyDeclaration
{
    /// <summary>
    ///     Creates a no-tenant declaration with the reason the message has no tenant.
    /// </summary>
    /// <param name="reason">Why the message has no tenant.</param>
    /// <exception cref="ArgumentException"><paramref name="reason" /> is null or whitespace.</exception>
    public NoTenantDeclaration(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    /// <inheritdoc />
    public override bool RequiresTenant => false;

    /// <summary>
    ///     Gets the reason the message has no tenant.
    /// </summary>
    public string Reason { get; init; }
}
