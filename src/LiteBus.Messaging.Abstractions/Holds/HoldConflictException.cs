using System;
using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Raised when a pipeline hold cannot be acquired within its configured patience window.
/// </summary>
public sealed class HoldConflictException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="HoldConflictException" /> class.
    /// </summary>
    /// <param name="conflictRefusalCode">The refusal code identifying the hold conflict.</param>
    /// <param name="keys">The hold keys that could not be acquired in time.</param>
    /// <param name="message">The human-readable conflict description.</param>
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
    ///     Gets the hold keys involved in the conflict.
    /// </summary>
    public IReadOnlyList<HoldKey> Keys { get; }
}
