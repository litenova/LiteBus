using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Defines SQLite audit store and schema bootstrap options.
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
    ///     Gets the SQLite table name that stores staged and linked audit documents.
    /// </summary>
    public string TableName { get; init; } = "litebus_audit_records";

    /// <summary>
    ///     Gets the SQLite table name that stores one head row per chain segment.
    /// </summary>
    public string HeadsTableName { get; init; } = "litebus_audit_heads";

    /// <summary>
    ///     Gets the SQLite table name that stores checkpoints with their publish state.
    /// </summary>
    public string CheckpointsTableName { get; init; } = "litebus_audit_checkpoints";

    /// <summary>
    ///     Gets a value indicating whether the application host should create the audit schema on startup.
    /// </summary>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="SqliteAuditSchemaInitializer" /> creates the schema on host startup,
    ///     so schema creation runs before auditing starts. Production systems that use external migrations should set
    ///     this to <see langword="false" /> and apply the canonical SQL files from
    ///     <see cref="SqliteAuditSchema.SqlFiles" /> or the script from
    ///     <see cref="SqliteAuditSchema.GetCreateScript(SqliteAuditStoreOptions?)" />.
    /// </remarks>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether startup should fail when the audit tables do not match
    ///     <see cref="SqliteAuditSchema.CurrentSchemaVersion" />.
    /// </summary>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="SqliteAuditSchemaInitializer" /> validates the schema during host
    ///     startup even if <see cref="EnsureSchemaCreationOnStartup" /> is <see langword="false" />. Validation runs
    ///     after ensure when both options are enabled.
    /// </remarks>
    public bool ValidateSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether schema creation installs SQLite append-only <c>BEFORE UPDATE</c> and
    ///     <c>BEFORE DELETE</c> triggers on the audit records table.
    /// </summary>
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
