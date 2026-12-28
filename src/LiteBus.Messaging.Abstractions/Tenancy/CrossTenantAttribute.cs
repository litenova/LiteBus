using System;

namespace LiteBus.Messaging.Abstractions.Tenancy;

/// <summary>
///     Declares that the annotated message runs across tenants under a stated reason, such as a retention or integrity
///     job, and records why.
/// </summary>
/// <remarks>
///     The attribute records why the message may act across tenants, beside the message itself. It is the lightweight
///     form of a tenancy declaration: when a message needs richer configuration, declare
///     <c>ITenancyDefinition&lt;TMessage&gt;</c> in a definition class instead, and the definition wins when both are
///     present because both contribute the same <see cref="TenancyDeclaration" /> and the definition is applied last.
///     Pair with <see cref="TenantRequiredAttribute" /> and <see cref="NoTenantAttribute" />, so a message carrying
///     none of the three can be reported as undeclared.
/// </remarks>
/// <example>
///     <code><![CDATA[
/// [CrossTenant("the retention job purges expired entries across every workspace")]
/// public sealed record PurgeExpiredEntriesCommand(DateOnly Before) : ICommand;
/// ]]></code>
/// </example>
[MessageDeclaration(typeof(TenancyDeclaration))]
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class CrossTenantAttribute : Attribute, IMessageDeclarationSource
{
    /// <summary>
    ///     Creates a cross-tenant attribute with the reason the message may act across tenants.
    /// </summary>
    /// <param name="reason">Why the message may act across tenants.</param>
    /// <exception cref="ArgumentException"><paramref name="reason" /> is null, empty, or whitespace.</exception>
    public CrossTenantAttribute(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    /// <summary>
    ///     Gets the reason the message may act across tenants.
    /// </summary>
    public string Reason { get; }

    /// <inheritdoc />
    public Type DeclarationType => typeof(TenancyDeclaration);

    /// <inheritdoc />
    public object CreateDeclaration()
    {
        return TenancyDeclaration.CrossTenant(Reason);
    }
}
