using System;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Entity Framework Core persistence model for one command idempotency claim record.
/// </summary>
public sealed class IdempotencyRecordEntity
{
    /// <summary>
    ///     Gets or sets the scoped idempotency key that uniquely identifies the record.
    /// </summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the serialized command result stored for replay when completed, or <see langword="null" />.
    /// </summary>
    public string? Payload { get; set; }

    /// <summary>
    ///     Gets or sets the optional content fingerprint captured when the key was claimed.
    /// </summary>
    public string? Fingerprint { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether the claimed command finished and settled the record.
    /// </summary>
    public bool IsCompleted { get; set; }

    /// <summary>
    ///     Gets or sets the UTC timestamp when the current claim was acquired or taken over.
    /// </summary>
    public DateTimeOffset ClaimedAt { get; set; }

    /// <summary>
    ///     Gets or sets the UTC timestamp when the claim was completed, or <see langword="null" /> while in flight.
    /// </summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>
    ///     Gets or sets the fencing token held by the active claimant.
    /// </summary>
    public string? ClaimToken { get; set; }
}
