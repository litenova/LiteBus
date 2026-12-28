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
    ///     Creates a hold acquisition request from its ordered keys, patience window, and conflict refusal code.
    /// </summary>
    /// <param name="keys">The deduplicated hold keys sorted ordinally by key.</param>
    /// <param name="patience">The maximum time to wait before refusing with conflict. Must be greater than <see cref="TimeSpan.Zero" />.</param>
    /// <param name="conflictRefusalCode">The refusal code carried when acquisition times out.</param>
    /// <exception cref="ArgumentNullException"><paramref name="keys" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="patience" /> is less than or equal to <see cref="TimeSpan.Zero" />.</exception>
    /// <exception cref="ArgumentException"><paramref name="conflictRefusalCode" /> is null, empty, or whitespace.</exception>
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
    /// <remarks>
    ///     The constructor stores the list as supplied. Callers deduplicate the keys and sort them ordinally by
    ///     <see cref="HoldKey.Key" /> before requesting the hold, so acquisition follows one canonical order.
    /// </remarks>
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
