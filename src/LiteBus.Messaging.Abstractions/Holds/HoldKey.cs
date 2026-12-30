using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Identifies one lock key and acquisition mode requested by a pipeline hold declaration.
/// </summary>
/// <remarks>
///     Equality compares <c>Key</c> and <c>Mode</c>, so two hold keys with the same key string and mode are
///     interchangeable.
/// </remarks>
public sealed record HoldKey
{
    /// <summary>
    ///     Creates a hold key from a stable logical lock key and its acquisition mode.
    /// </summary>
    /// <param name="key">The stable logical lock key.</param>
    /// <param name="mode">The acquisition mode for the key.</param>
    /// <exception cref="ArgumentException"><paramref name="key" /> is null, empty, or whitespace.</exception>
    public HoldKey(string key, HoldMode mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Key = key;
        Mode = mode;
    }

    /// <summary>
    ///     Gets the stable logical lock key.
    /// </summary>
    public string Key { get; }

    /// <summary>
    ///     Gets the acquisition mode for this key.
    /// </summary>
    public HoldMode Mode { get; }
}
