using System;
using LiteBus.Auditing.Abstractions;
using System.Collections.Generic;

namespace LiteBus.Auditing.Storage.Marten;

/// <summary>
///     Marten document for one stored audit checkpoint.
/// </summary>
/// <remarks>
///     <para>
///         Stored when a checkpoint is cut and then published, so <see cref="MartenAuditCheckpointSource" /> can
///         answer verification without an external store. The document identity is the checkpoint identity and stays
///         stable across publish retries, so anchors never diverge. Checkpoints of one segment order by sequence.
///     </para>
///     <para>
///         Properties are settable because Marten materializes documents through setters.
///     </para>
/// </remarks>
public sealed class MartenAuditCheckpoint
{
    /// <summary>
    ///     Checkpoint identity, which is also the document identity.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    ///     Segment the checkpoint covers.
    /// </summary>
    public string Segment { get; set; } = string.Empty;

    /// <summary>
    ///     Sequence of the last document the checkpoint covers.
    /// </summary>
    public long Sequence { get; set; }

    /// <summary>
    ///     Number of documents in the segment at the checkpoint. Proves coverage at verification.
    /// </summary>
    public long Count { get; set; }

    /// <summary>
    ///     Hash of the document at <see cref="Sequence" />.
    /// </summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>
    ///     Name of the hash scheme the covered document was written with.
    /// </summary>
    public string HashScheme { get; set; } = string.Empty;

    /// <summary>
    ///     Reason the checkpoint was cut.
    /// </summary>
    public AuditCheckpointKind Kind { get; set; }

    /// <summary>
    ///     Time the checkpoint was cut.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    ///     Signature over the checkpoint, or <see langword="null" /> when no signer is configured.
    /// </summary>
    public AuditCheckpointSignature? Signature { get; set; }

    /// <summary>
    ///     Free-form label distinguishing checkpoints cut on different schedules, or <see langword="null" /> when
    ///     the checkpoint carries no label.
    /// </summary>
    public string? Label { get; set; }

    /// <summary>
    ///     Whether the checkpoint reached its publishers.
    /// </summary>
    public CheckpointPublishState PublishState { get; set; }

    /// <summary>
    ///     Number of publish attempts made for the checkpoint.
    /// </summary>
    public int PublishAttempts { get; set; }

    /// <summary>
    ///     Last publish error, or <see langword="null" /> when no attempt failed yet.
    /// </summary>
    public string? LastPublishError { get; set; }

    /// <summary>
    ///     Every signature over the checkpoint. A log signature, a timestamp, and witness cosignatures can coexist
    ///     in this list.
    /// </summary>
    public List<AuditCheckpointSignature> Signatures { get; set; } = [];

    /// <summary>
    ///     Creates a stored document from a checkpoint.
    /// </summary>
    /// <param name="checkpoint">The checkpoint that was cut, with its publish state and signatures.</param>
    /// <returns>Stored document carrying every field of <paramref name="checkpoint" />.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="checkpoint" /> is <see langword="null" />.</exception>
    public static MartenAuditCheckpoint FromAuditCheckpoint(AuditCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);

        return new MartenAuditCheckpoint
        {
            Id = checkpoint.Id,
            Segment = checkpoint.Segment,
            Sequence = checkpoint.Sequence,
            Count = checkpoint.Count,
            Hash = checkpoint.Hash,
            HashScheme = checkpoint.HashScheme,
            Kind = checkpoint.Kind,
            CreatedAt = checkpoint.CreatedAt,
            Signature = checkpoint.Signature,
            Label = checkpoint.Label,
            PublishState = checkpoint.PublishState,
            PublishAttempts = checkpoint.PublishAttempts,
            LastPublishError = checkpoint.LastPublishError,
            Signatures = [.. checkpoint.Signatures]
        };
    }

    /// <summary>
    ///     Reads the stored document back as a checkpoint.
    /// </summary>
    /// <returns>Checkpoint reconstructed from this document, including publish state and signatures.</returns>
    public AuditCheckpoint ToAuditCheckpoint()
    {
        return new AuditCheckpoint(Id, Segment, Sequence, Count, Hash, HashScheme, Kind, CreatedAt)
        {
            Signature = Signature,
            Label = Label,
            PublishState = PublishState,
            PublishAttempts = PublishAttempts,
            LastPublishError = LastPublishError,
            Signatures = [.. Signatures]
        };
    }
}
