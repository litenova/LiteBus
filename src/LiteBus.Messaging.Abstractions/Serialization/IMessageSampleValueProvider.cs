using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Supplies sample values for open families of custom types during host validation round-trip checks.
/// </summary>
public interface IMessageSampleValueProvider
{
    /// <summary>
    ///     Determines whether this provider can create a sample value for <paramref name="type" />.
    /// </summary>
    /// <param name="type">The CLR type to test.</param>
    /// <returns><see langword="true" /> when this provider handles <paramref name="type" />; otherwise, <see langword="false" />.</returns>
    bool CanCreate(Type type);

    /// <summary>
    ///     Creates a non-default sample value for <paramref name="type" />.
    /// </summary>
    /// <param name="type">The CLR type to sample.</param>
    /// <param name="context">The sampling context including depth and nested sample callback.</param>
    /// <returns>The created sample value.</returns>
    object? Create(Type type, MessageSampleContext context);
}
