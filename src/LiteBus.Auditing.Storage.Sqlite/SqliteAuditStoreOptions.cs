using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     SQLite audit store options: table names, plus startup schema behavior.
/// </summary>
/// <remarks>
///     The audit store keeps three tables in one SQLite database: the records table holds staged and linked documents,
///     the heads table holds one row per chain segment, and the checkpoints table holds stored checkpoints with their
///     publish state. <see cref="TableName" /> names the records table, which is tracked alongside the heads and
///     checkpoints tables in the schema version metadata table.
/// </remarks>
public sealed record SqliteAuditStoreOptions : SqliteSchemaStoreOptions, ISqliteStoreTableOptions
{
    /// <summary>
    ///     SQLite table that stores staged and linked audit documents.
    /// </summary>
    /// <value>Default is <c>litebus_audit_records</c>.</value>
    public string TableName { get; init; } = "litebus_audit_records";

    /// <summary>
    ///     SQLite table that stores one head row per chain segment.
    /// </summary>
    /// <value>Default is <c>litebus_audit_heads</c>.</value>
    public string HeadsTableName { get; init; } = "litebus_audit_heads";

    /// <summary>
    ///     SQLite table that stores checkpoints with their publish state.
    /// </summary>
    /// <value>Default is <c>litebus_audit_checkpoints</c>.</value>
    public string CheckpointsTableName { get; init; } = "litebus_audit_checkpoints";

    /// <summary>
    ///     Whether the host creates the audit schema on startup.
    /// </summary>
    /// <value>Default is <see langword="true" />.</value>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="SqliteAuditSchemaInitializer" /> creates the schema on host startup,
    ///     before auditing starts. Set <see langword="false" /> when migrations are managed externally, and apply the
    ///     canonical SQL files from <see cref="SqliteAuditSchema.SqlFiles" /> or the script from
    ///     <see cref="SqliteAuditSchema.GetCreateScript(SqliteAuditStoreOptions?)" />.
    /// </remarks>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Whether startup fails when the audit tables do not match <see cref="SqliteAuditSchema.CurrentSchemaVersion" />.
    /// </summary>
    /// <value>Default is <see langword="true" />.</value>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="SqliteAuditSchemaInitializer" /> validates the schema during host
    ///     startup even if <see cref="EnsureSchemaCreationOnStartup" /> is <see langword="false" />. Validation runs
    ///     after ensure when both options are enabled.
    /// </remarks>
    public bool ValidateSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Whether schema creation installs SQLite append-only <c>BEFORE UPDATE</c> and <c>BEFORE DELETE</c> triggers
    ///     on the audit records table.
    /// </summary>
    /// <value>Default is <see langword="false" />.</value>
    /// <remarks>
    ///     When <see langword="true" />, updates to linked rows (<c>OLD.sequence &gt; 0</c>) and deletes on the
    ///     records table are aborted at the SQLite engine level. Leave <see langword="false" /> when retention expiry
    ///     or segment erasure must delete rows from the records table.
    /// </remarks>
    public bool EnableAppendOnlyTriggers { get; init; }

    /// <summary>
    ///     Validates the table names before the store is used.
    /// </summary>
    /// <exception cref="ArgumentException">
    ///     A table name is null, empty, or whitespace.
    /// </exception>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(TableName);
        ArgumentException.ThrowIfNullOrWhiteSpace(HeadsTableName);
        ArgumentException.ThrowIfNullOrWhiteSpace(CheckpointsTableName);
        ArgumentException.ThrowIfNullOrWhiteSpace(MetadataTableName);
    }
}
