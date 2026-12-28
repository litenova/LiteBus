using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Declares that a message is deliberately exempt from authorization, and records why.
/// </summary>
/// <remarks>
///     An exemption is a decision, not an omission. Recording the rationale beside the message is what makes the
///     selection of authorized messages reviewable. Create it through <see cref="AuthorizationDeclaration.Exempt" />.
/// </remarks>
/// <example>
///     <code><![CDATA[
/// AuthorizationDeclaration.Exempt("the vault catalogue is public, so there is no actor to authorize")
/// ]]></code>
/// </example>
public sealed record AuthorizationExemptDeclaration : AuthorizationDeclaration
{
    /// <summary>
    ///     Creates an exempt declaration with the recorded rationale.
    /// </summary>
    /// <param name="rationale">The recorded reason the message needs no authorization.</param>
    /// <exception cref="ArgumentException"><paramref name="rationale" /> is null or whitespace.</exception>
    public AuthorizationExemptDeclaration(string rationale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rationale);
        Rationale = rationale;
    }

    /// <inheritdoc />
    public override bool RequiresAuthorization => false;

    /// <summary>
    ///     The recorded reason the message needs no authorization.
    /// </summary>
    public string Rationale { get; init; }
}
