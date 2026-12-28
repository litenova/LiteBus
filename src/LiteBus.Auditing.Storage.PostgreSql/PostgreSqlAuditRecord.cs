using System;
using LiteBus.Auditing.Abstractions;
using System.Collections.Generic;

namespace LiteBus.Auditing.Storage.PostgreSql;

/// <summary>
///     PostgreSQL document for one audit record, with the actor flattened into scalar properties.
/// </summary>
/// <remarks>
///     <para>
///         A flattened copy of <see cref="AuditRecord" />, one document per mediated message. The store serializes the
///         whole document as JSON into the records table and indexes the chain position, the segment, and the tenant
///         in columns.
///     </para>
///     <para>
///         Payload properties are init-only because the mapper sets them once. Chain properties are settable because
///         the linker assigns the chain position on the staged instance before appending it. The document identity is
///         the <see cref="AuditRecord.Id" /> of the record it was mapped from, so a record delivered twice overwrites
///         rather than duplicates.
///     </para>
///     <para>
///         With the hash chain enabled, linked records also carry <see cref="Segment" />, <see cref="Sequence" />,
///         <see cref="PreviousHash" />, <see cref="Hash" />, and <see cref="HashScheme" />. A staged record the linker
///         has not positioned yet has sequence zero. Records written without the chain keep sequence zero and
///         <see langword="null" /> hashes.
///     </para>
/// </remarks>
public sealed class PostgreSqlAuditRecord : IAuditChainDocument
{
    /// <summary>
    ///     Document identity, which is the identifier of the audit record it was mapped from.
    /// </summary>
    public Guid Id { get; init; }

    /// <summary>
    ///     Use-case identity of the action, such as <c>orders.place-order</c>.
    /// </summary>
    public string Action { get; init; } = string.Empty;

    /// <summary>
    ///     Stable identifier of the actor, when one was established.
    /// </summary>
    public string? ActorId { get; init; }

    /// <summary>
    ///     Kind of actor that acted, such as <c>user</c> or <c>system</c>.
    /// </summary>
    public string? ActorKind { get; init; }

    /// <summary>
    ///     Name recorded for a reader in place of the actor identifier.
    /// </summary>
    public string? ActorDisplayName { get; init; }

    /// <summary>
    ///     Identifier of the actor this one acted for, where the action was delegated.
    /// </summary>
    public string? ActorOnBehalfOf { get; init; }

    /// <summary>
    ///     How the action ended.
    /// </summary>
    public AuditOutcome Outcome { get; init; }

    /// <summary>
    ///     Time the action occurred.
    /// </summary>
    public DateTimeOffset OccurredAt { get; init; }

    /// <summary>
    ///     How long the mediation took.
    /// </summary>
    public TimeSpan Duration { get; init; }

    /// <summary>
    ///     Category used to group the record for review and retention.
    /// </summary>
    public string? Category { get; init; }

    /// <summary>
    ///     Kind of resource acted on, such as <c>order</c>.
    /// </summary>
    public string? TargetKind { get; init; }

    /// <summary>
    ///     Identifier of the resource acted on.
    /// </summary>
    public string? TargetId { get; init; }

    /// <summary>
    ///     Reason the action was taken, where the action requires one.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    ///     Stable failure code for a non-success outcome.
    /// </summary>
    public string? FailureCode { get; init; }

    /// <summary>
    ///     CLR type name of the message that produced this record.
    /// </summary>
    public string? MessageType { get; init; }

    /// <summary>
    ///     Correlation identifier tying this record to the diagnostic log lines for the same request.
    /// </summary>
    public string? CorrelationId { get; init; }

    /// <summary>
    ///     Tenant the action happened in.
    /// </summary>
    public string? TenantId { get; init; }

    /// <summary>
    ///     Additional non-identifying properties attached by the handler.
    /// </summary>
    public Dictionary<string, string> Properties { get; init; } = new(StringComparer.Ordinal);

    /// <summary>
    ///     Hash-chain segment the record was appended to, or <see langword="null" /> when the record was written
    ///     without the hash chain.
    /// </summary>
    public string? Segment { get; set; }

    /// <summary>
    ///     Sequence number inside its segment, starting at one, or zero for a staged record that is not linked yet
    ///     and for records written without the hash chain.
    /// </summary>
    public long Sequence { get; set; }

    /// <summary>
    ///     Chain hash of the previous record in the segment, or <see langword="null" /> for the first record of a
    ///     segment, for a staged record without a position, and for records written without the hash chain.
    /// </summary>
    public string? PreviousHash { get; set; }

    /// <summary>
    ///     Chain hash over the canonical form of the record, or <see langword="null" /> for a staged record without
    ///     a position and for records written without the hash chain.
    /// </summary>
    public string? Hash { get; set; }

    /// <summary>
    ///     Name of the hash scheme the hash was computed with, or <see langword="null" /> for staged records without
    ///     a position, for records written without the hash chain, and for records written before schemes existed.
    /// </summary>
    /// <value>
    ///     The scheme name, which verification uses to pick the canonical form, link rule, and hasher per record.
    ///     Records that carry <see langword="null" /> were hashed with the default scheme.
    /// </value>
    public string? HashScheme { get; set; }
}
