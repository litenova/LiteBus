using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     The idempotency key a pipeline stage resolved for the message in flight.
/// </summary>
/// <param name="Value">The key, which must be stable across deliveries of the same intent.</param>
/// <exception cref="ArgumentException"><paramref name="Value" /> is null, empty, or whitespace.</exception>
/// <remarks>
///     Use this type when the key cannot be projected from the message because deriving it needs verification or a
///     lookup. A guard performs that work and stores the key in <see cref="IExecutionContext.Data" /> before the
///     idempotency shortcut runs. Declare the message with <see cref="IdempotencyDeclaration.KeyedByContext" /> to
///     require the key. The shortcut records the grant, so the completion handler settles from that record without
///     resolving the key again.
/// </remarks>
/// <example>
///     Supply the verified provider event id from a guard:
///     <code><![CDATA[
///     context.Data.Set(new SuppliedIdempotencyKey(verified.EventId));
///     ]]></code>
/// </example>
public sealed record SuppliedIdempotencyKey(string Value)
{
    /// <summary>
    ///     Gets the key, which must be stable across deliveries of the same intent.
    /// </summary>
    public string Value { get; } = string.IsNullOrWhiteSpace(Value)
        ? throw new ArgumentException("The supplied idempotency key must not be blank.", nameof(Value))
        : Value;
}
