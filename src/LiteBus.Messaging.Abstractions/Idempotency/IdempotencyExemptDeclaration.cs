using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Declares that a message is deliberately exempt from idempotency, and records why.
/// </summary>
/// <remarks>
///     Create it through <see cref="IdempotencyDeclaration.Exempt" />. The idempotency shortcut passes an exempt
///     message through without claiming a key, and the recorded rationale states why a repeat needs no recognition.
/// </remarks>
public sealed record IdempotencyExemptDeclaration : IdempotencyDeclaration
{
    /// <summary>
    ///     Creates an exempt idempotency declaration with its recorded rationale.
    /// </summary>
    /// <param name="rationale">The recorded reason a repeat of the message needs no recognition.</param>
    /// <exception cref="ArgumentException"><paramref name="rationale" /> is null or whitespace.</exception>
    public IdempotencyExemptDeclaration(string rationale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rationale);
        Rationale = rationale;
    }

    /// <inheritdoc />
    public override bool RequiresIdempotency => false;

    /// <summary>
    ///     Gets the recorded reason a repeat of the message needs no recognition.
    /// </summary>
    public string Rationale { get; init; }
}
