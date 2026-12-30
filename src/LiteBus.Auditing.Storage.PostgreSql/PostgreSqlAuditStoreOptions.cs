using System;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Auditing.Storage.PostgreSql;

/// <summary>
///     PostgreSQL audit store options: schema and table names, plus startup schema behavior.
/// </summary>
/// <remarks>
///     The audit store keeps three tables in one schema: the records table holds staged and linked documents, the
///     heads table holds one row per chain segment, and the checkpoints table holds stored checkpoints with their
///     publish state. <see cref="TableName" /> names the records table, which is the primary store table the schema
///     version metadata tracks alongside the other two.
/// </remarks>
public sealed record PostgreSqlAuditStoreOptions : PostgreSqlSchemaStoreOptions, IPostgreSqlStoreTableOptions
{
    /// <summary>
    ///     PostgreSQL schema that stores audit records, heads, and checkpoints.
    /// </summary>
    /// <value>Default is <c>public</c>.</value>
    public string SchemaName { get; init; } = "public";

    /// <summary>
    ///     PostgreSQL table that stores staged and linked audit documents.
    /// </summary>
    /// <value>Default is <c>litebus_audit_records</c>.</value>
    public string TableName { get; init; } = "litebus_audit_records";

    /// <summary>
    ///     PostgreSQL table that stores one head row per chain segment.
    /// </summary>
    /// <value>Default is <c>litebus_audit_heads</c>.</value>
    public string HeadsTableName { get; init; } = "litebus_audit_heads";

    /// <summary>
    ///     PostgreSQL table that stores checkpoints with their publish state.
    /// </summary>
    /// <value>Default is <c>litebus_audit_checkpoints</c>.</value>
    public string CheckpointsTableName { get; init; } = "litebus_audit_checkpoints";

    /// <summary>
    ///     Whether the host creates the audit schema on startup.
    /// </summary>
    /// <value>Default is <see langword="true" />.</value>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="PostgreSqlAuditSchemaInitializer" /> creates the schema on host
    ///     startup, before auditing starts. Set <see langword="false" /> when migrations are managed externally, and
    ///     apply the canonical SQL files from <see cref="PostgreSqlAuditSchema.SqlFiles" /> or the script from
    ///     <see cref="PostgreSqlAuditSchema.GetCreateScript(PostgreSqlAuditStoreOptions?)" />.
    /// </remarks>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Whether startup fails when the audit tables do not match <see cref="PostgreSqlAuditSchema.CurrentSchemaVersion" />.
    /// </summary>
    /// <value>Default is <see langword="true" />.</value>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="PostgreSqlAuditSchemaInitializer" /> validates the schema during
    ///     host startup even if <see cref="EnsureSchemaCreationOnStartup" /> is <see langword="false" />. Validation
    ///     runs after ensure when both options are enabled.
    /// </remarks>
    public bool ValidateSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Validates the schema and table names before the store is used.
    /// </summary>
    /// <exception cref="ArgumentException">
    ///     A schema or table name is null, empty, or whitespace.
    /// </exception>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(SchemaName);
        ArgumentException.ThrowIfNullOrWhiteSpace(TableName);
        ArgumentException.ThrowIfNullOrWhiteSpace(HeadsTableName);
        ArgumentException.ThrowIfNullOrWhiteSpace(CheckpointsTableName);
        ArgumentException.ThrowIfNullOrWhiteSpace(MetadataSchemaName);
        ArgumentException.ThrowIfNullOrWhiteSpace(MetadataTableName);
    }
}
