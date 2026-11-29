using System;
using System.Linq;
using LiteBus.Auditing.Abstractions;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Maps a LiteBus <see cref="AuditRecord" /> to the <see cref="SqliteAuditRecord" /> document the SQLite audit
///     store keeps.
/// </summary>
/// <remarks>
///     The default mapper the SQLite audit store registers: a flattened copy of the record with the actor unfolded
///     into scalar properties, one document per mediated message. The document identity is the record identity, so a
///     record delivered twice overwrites rather than duplicates. The chain writer fills the chain fields afterwards,
///     so the mapped document leaves them empty.
/// </remarks>
public sealed class SqliteAuditRecordMapper : AuditRecordMapper<SqliteAuditRecord>
{
    /// <inheritdoc />
    public override SqliteAuditRecord Map(AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new SqliteAuditRecord
        {
            Id = record.Id,
            Action = record.Action,
            ActorId = record.Actor?.Id,
            ActorKind = record.Actor?.Kind,
            ActorDisplayName = record.Actor?.DisplayName,
            ActorOnBehalfOf = record.Actor?.OnBehalfOf,
            Outcome = record.Outcome,
            OccurredAt = record.OccurredAt,
            Duration = record.Duration,
            Category = record.Category,
            TargetKind = record.TargetKind,
            TargetId = record.TargetId,
            Reason = record.Reason,
            FailureCode = record.FailureCode,
            MessageType = record.MessageType,
            CorrelationId = record.CorrelationId,
            TenantId = record.TenantId,
            Properties = record.Properties.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value,
                StringComparer.Ordinal)
        };
    }
}
