using System;
using LiteBus.Auditing.Abstractions;
using System.Collections.Generic;
using Marten.Schema;

namespace LiteBus.Auditing.Storage.Marten;

/// <summary>
///     Marten document for the head of one audit chain segment.
/// </summary>
/// <remarks>
///     <para>
///         One head per segment. The document identity is the segment key. The head carries the sequence number and
///         hash of the last record appended, so every append loads the head, assigns the next sequence numbers, and
///         stores the head back in the same session as the records.
///     </para>
///     <para>
///         Optimistic concurrency serializes appends: two writers that load the same head contend on one row, the
///         loser fails its commit and retries against the winner, and two records never share a sequence number.
///         Marten creates storage for this document on first use under its default auto-create setting. The head also
///         carries the tenant and attributes the segmenter described, the opening time, the document count, the last
///         checkpoint position, and the expiry flag. An expired segment accepts no further records.
///     </para>
///     <para>
///         Properties are settable because Marten materializes documents through setters.
///     </para>
/// </remarks>
[UseOptimisticConcurrency]
public sealed class MartenAuditSegmentHead
{
    /// <summary>
    ///     Segment key, which is also the document identity.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    ///     Tenant the segment belongs to, or <see langword="null" /> when the segment is not tenant-scoped.
    /// </summary>
    public string? TenantId { get; set; }

    /// <summary>
    ///     Attributes such as retention class and year, stored so listing, expiry, and erasure select segments
    ///     without parsing keys.
    /// </summary>
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    ///     Time the segment was opened.
    /// </summary>
    public DateTimeOffset OpenedAt { get; set; }

    /// <summary>
    ///     Sequence number of the last record appended to the segment.
    /// </summary>
    public long LastSequence { get; set; }

    /// <summary>
    ///     Chain hash of the last record appended to the segment.
    /// </summary>
    public string? LastHash { get; set; }

    /// <summary>
    ///     Number of linked documents stored in the segment, including a genesis document when the segmenter wrote
    ///     one.
    /// </summary>
    public long Count { get; set; }

    /// <summary>
    ///     Sequence number covered by the last checkpoint, or <see langword="null" /> when no checkpoint was cut yet.
    /// </summary>
    public long? LastCheckpointSequence { get; set; }

    /// <summary>
    ///     Time the last checkpoint was cut, or <see langword="null" /> when no checkpoint was cut yet.
    /// </summary>
    public DateTimeOffset? LastCheckpointAt { get; set; }

    /// <summary>
    ///     Name of the hash scheme the last record was written with, or <see langword="null" /> for heads written
    ///     before schemes existed. New heads leave it <see langword="null" />; the engine reads the scheme of the
    ///     covered document.
    /// </summary>
    public string? HashScheme { get; set; }

    /// <summary>
    ///     Whether the segment has expired and no longer accepts records.
    /// </summary>
    public bool Expired { get; set; }

    /// <summary>
    ///     Head version the store checks on a conditional write.
    /// </summary>
    public long Version { get; set; }

    /// <summary>
    ///     Creates a stored head document from a segment head.
    /// </summary>
    /// <param name="head">Segment head to store, with its segment identity and position.</param>
    /// <returns>Stored document carrying <paramref name="head" />.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="head" /> is <see langword="null" />.</exception>
    public static MartenAuditSegmentHead FromAuditSegmentHead(AuditSegmentHead head)
    {
        ArgumentNullException.ThrowIfNull(head);

        return new MartenAuditSegmentHead
        {
            Id = head.Info.Key,
            TenantId = head.Info.TenantId,
            Attributes = new Dictionary<string, string>(head.Info.Attributes, StringComparer.Ordinal),
            OpenedAt = head.Info.OpenedAt,
            LastSequence = head.LastSequence,
            LastHash = head.LastHash,
            Count = head.Count,
            LastCheckpointSequence = head.LastCheckpointSequence,
            LastCheckpointAt = head.LastCheckpointAt,
            Expired = head.Expired,
            Version = head.Version
        };
    }

    /// <summary>
    ///     Reads the stored document back as a segment head.
    /// </summary>
    /// <returns>Segment head reconstructed from this document.</returns>
    public AuditSegmentHead ToAuditSegmentHead()
    {
        return new AuditSegmentHead(
            new AuditSegmentInfo(
                Id,
                TenantId,
                new Dictionary<string, string>(Attributes, StringComparer.Ordinal),
                OpenedAt),
            LastSequence,
            LastHash,
            Count,
            LastCheckpointSequence,
            LastCheckpointAt,
            Expired,
            Version);
    }

    /// <summary>
    ///     Copies the fields of an updated head onto this loaded document, in place.
    /// </summary>
    /// <param name="updated">The head after the append.</param>
    /// <remarks>
    ///     The loaded document is updated in place, never replaced, so the Marten optimistic concurrency check still
    ///     asserts the version captured at load. The identity and the segment metadata stay as stored; every other
    ///     field comes from <paramref name="updated" />.
    /// </remarks>
    internal void Apply(AuditSegmentHead updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        LastSequence = updated.LastSequence;
        LastHash = updated.LastHash;
        Count = updated.Count;
        LastCheckpointSequence = updated.LastCheckpointSequence;
        LastCheckpointAt = updated.LastCheckpointAt;
        Expired = updated.Expired;
        Version = updated.Version;
    }
}
