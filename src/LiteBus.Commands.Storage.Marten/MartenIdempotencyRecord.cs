using System;

namespace LiteBus.Commands.Storage.Marten;

/// <summary>
///     Carries one scoped idempotency key as a Marten document for <see cref="MartenIdempotencyStore" />.
/// </summary>
/// <remarks>
///     <para>
///         The document identity is the scoped idempotency key, so two concurrent claims of one key contend on one
///         row and only one of them is granted. Marten creates the storage for this document on first use under its
///         default auto-create setting; the application only names it explicitly when it wants to pin the schema,
///         with <c>options.Schema.For&lt;MartenIdempotencyRecord&gt;()</c> in its Marten configuration.
///     </para>
///     <para>
///         The properties carry setters because Marten materializes documents through them.
///     </para>
/// </remarks>
public sealed class MartenIdempotencyRecord
{
    /// <summary>
    ///     Scoped idempotency key, stored as the document identity so concurrent claims contend on one row.
    /// </summary>
    /// <value>
    ///     The empty string at declaration. The store sets it to the scoped key on every claim.
    /// </value>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    ///     Fingerprint supplied by the claimant, checked on replay of a completed key.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> when the claimant supplied no fingerprint.
    /// </value>
    public string? Fingerprint { get; set; }

    /// <summary>
    ///     Marks the key as applied by a completed mediation.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> while the claim is unsettled.
    /// </value>
    public bool IsCompleted { get; set; }

    /// <summary>
    ///     Serialized result recorded when the key was applied, replayed by the declaration on a later claim.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> while the claim is unsettled, and whenever no result was recorded.
    /// </value>
    public string? Payload { get; set; }

    /// <summary>
    ///     Token fencing the current claim holder against late settles after a takeover.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> for a document written before fencing existed. No settle matches such a document.
    /// </value>
    public string? ClaimToken { get; set; }

    /// <summary>
    ///     Time the current claim was granted, read from the store clock and compared against the claim timeout.
    /// </summary>
    /// <value>
    ///     The zero value of <see cref="DateTimeOffset" /> at declaration.
    /// </value>
    public DateTimeOffset ClaimedAt { get; set; }

    /// <summary>
    ///     Time the key was applied by the mediation that completed the claim.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> while the claim is unsettled.
    /// </value>
    public DateTimeOffset? CompletedAt { get; set; }
}
