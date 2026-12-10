using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Captures the ordered hold keys, patience window, and conflict refusal code for one hold acquisition request.
/// </summary>
[DebuggerDisplay("Keys = {Keys.Count}, Patience = {Patience}, Code = {ConflictRefusalCode}")]
public sealed record HoldAcquireRequest
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="HoldAcquireRequest" /> class.
    /// </summary>
    /// <param name="keys">The deduplicated hold keys sorted ordinally by key.</param>
    /// <param name="patience">The maximum time to wait before refusing with conflict.</param>
    /// <param name="conflictRefusalCode">The refusal code carried when acquisition times out.</param>
    public HoldAcquireRequest(
        IReadOnlyList<HoldKey> keys,
        TimeSpan patience,
        string conflictRefusalCode)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(patience, TimeSpan.Zero);
        ArgumentException.ThrowIfNullOrWhiteSpace(conflictRefusalCode);

        Keys = keys;
        Patience = patience;
        ConflictRefusalCode = conflictRefusalCode;
    }

    /// <summary>
    ///     Gets the deduplicated hold keys sorted ordinally by key.
    /// </summary>
    public IReadOnlyList<HoldKey> Keys { get; }

    /// <summary>
    ///     Gets the maximum time to wait before refusing with conflict.
    /// </summary>
    public TimeSpan Patience { get; }

    /// <summary>
    ///     Gets the refusal code carried when acquisition times out.
    /// </summary>
    public string ConflictRefusalCode { get; }
}
