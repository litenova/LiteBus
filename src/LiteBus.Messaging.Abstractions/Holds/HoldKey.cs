using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Identifies one lock key and acquisition mode requested by a pipeline hold declaration.
/// </summary>
public sealed record HoldKey
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="HoldKey" /> class.
    /// </summary>
    /// <param name="key">The stable logical lock key.</param>
    /// <param name="mode">The acquisition mode for the key.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="key" /> is null, empty, or whitespace.</exception>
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
