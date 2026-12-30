using System;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core persistence model for one command idempotency claim record.
/// </summary>
public sealed class IdempotencyRecordEntity
{
    /// <summary>
    ///     Scoped idempotency key that uniquely identifies the record.
    /// </summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>
    ///     Serialized command result stored for replay once completed; <see langword="null" /> while in flight.
    /// </summary>
    public string? Payload { get; set; }

    /// <summary>
    ///     Content fingerprint captured when the key was claimed; <see langword="null" /> when none was supplied.
    /// </summary>
    public string? Fingerprint { get; set; }

    /// <summary>
    ///     Whether the claimed command finished and settled the record.
    /// </summary>
    public bool IsCompleted { get; set; }

    /// <summary>
    ///     UTC instant when the current claim was acquired or taken over.
    /// </summary>
    public DateTimeOffset ClaimedAt { get; set; }

    /// <summary>
    ///     UTC instant when the claim was completed; <see langword="null" /> while in flight.
    /// </summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>
    ///     Fencing token held by the active claimant.
    /// </summary>
    public string? ClaimToken { get; set; }
}
