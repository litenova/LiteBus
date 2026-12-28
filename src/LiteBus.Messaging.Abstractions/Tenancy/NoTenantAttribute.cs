using System;

namespace LiteBus.Messaging.Abstractions.Tenancy;

/// <summary>
///     Declares that the annotated message belongs to no tenant, such as sign-in, and records why.
/// </summary>
/// <remarks>
///     The attribute records why the message has no tenant, beside the message itself. It is the lightweight form of
///     a tenancy declaration: when a message needs richer configuration, declare
///     <c>ITenancyDefinition&lt;TMessage&gt;</c> in a definition class instead, and the definition wins when both are
///     present because both contribute the same <see cref="TenancyDeclaration" /> and the definition is applied last.
///     Pair with <see cref="TenantRequiredAttribute" /> and <see cref="CrossTenantAttribute" />, so a message carrying
///     none of the three can be reported as undeclared.
/// </remarks>
/// <example>
///     <code><![CDATA[
/// [NoTenant("sign-in creates the session, so there is no tenant yet")]
/// public sealed record SignInCommand(string Email, string Password) : ICommand<SessionToken>;
/// ]]></code>
/// </example>
[MessageDeclaration(typeof(TenancyDeclaration))]
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class NoTenantAttribute : Attribute, IMessageDeclarationSource
{
    /// <summary>
    ///     Creates a no-tenant attribute with the reason the message has no tenant.
    /// </summary>
    /// <param name="reason">Why the message has no tenant.</param>
    /// <exception cref="ArgumentException"><paramref name="reason" /> is null, empty, or whitespace.</exception>
    public NoTenantAttribute(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    /// <summary>
    ///     Gets the reason the message has no tenant.
    /// </summary>
    public string Reason { get; }

    /// <inheritdoc />
    public Type DeclarationType => typeof(TenancyDeclaration);

    /// <inheritdoc />
    public object CreateDeclaration()
    {
        return TenancyDeclaration.None(Reason);
    }
}
