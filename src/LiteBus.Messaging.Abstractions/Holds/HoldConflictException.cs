using System;
using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Raised when a pipeline hold cannot be acquired within its configured patience window.
/// </summary>
public sealed class HoldConflictException : Exception
{
    /// <summary>
    ///     Creates a hold conflict exception for the refusal code and keys that could not be acquired in time.
    /// </summary>
    /// <param name="conflictRefusalCode">The refusal code identifying the hold conflict.</param>
    /// <param name="keys">The hold keys that could not be acquired in time.</param>
    /// <param name="message">The conflict description, or <see langword="null" /> to use the default timeout message.</param>
    /// <exception cref="ArgumentException"><paramref name="conflictRefusalCode" /> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="keys" /> is <see langword="null" />.</exception>
    public HoldConflictException(
        string conflictRefusalCode,
        IReadOnlyList<HoldKey> keys,
        string? message = null)
        : base(message ?? $"Timed out acquiring hold ({conflictRefusalCode}).")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conflictRefusalCode);
        ArgumentNullException.ThrowIfNull(keys);

        ConflictRefusalCode = conflictRefusalCode;
        Keys = keys;
    }

    /// <summary>
    ///     Gets the refusal code identifying the hold conflict.
    /// </summary>
    public string ConflictRefusalCode { get; }

    /// <summary>
    ///     Gets the hold keys that could not be acquired within the patience window.
    /// </summary>
    public IReadOnlyList<HoldKey> Keys { get; }
}
