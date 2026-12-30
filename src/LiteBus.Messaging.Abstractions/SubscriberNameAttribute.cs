using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Stable name for an event handler in per-handler outbox delivery, in place of its full type name.
/// </summary>
/// <remarks>
///     Each per-handler envelope names its handler. Without this attribute the name is the handler's full
///     type name, so renaming the class or moving its namespace breaks envelopes already written. A
///     registration may supply the name instead, such as a projection name; the descriptor carries the
///     registration name. Dispatch matches by subscriber name or full type name, so envelopes written
///     before the attribute was added still reach the handler. The name must be non-empty, at most 200
///     characters, and use only letters, digits, <c>.</c>, <c>-</c> and <c>_</c>. Two handlers of one
///     event type cannot share a name.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SubscriberNameAttribute : Attribute
{
    /// <summary>
    ///     Creates the attribute with subscriber name <paramref name="name" />.
    /// </summary>
    /// <param name="name">Stable subscriber name, such as <c>billing.order-created</c>.</param>
    /// <exception cref="ArgumentException">
    ///     <paramref name="name" /> is <see langword="null" />, empty, or whitespace.
    /// </exception>
    public SubscriberNameAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>
    ///     Stable subscriber name recorded for the handler.
    /// </summary>
    public string Name { get; }
}
