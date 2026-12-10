using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Builds audit schema SQL scripts and supplies the table definitions validated by
///     <see cref="SqliteSchemaManager" />.
/// </summary>
internal static class SqliteAuditSchemaScripts
{
    /// <summary>
    ///     The assembly that embeds audit schema SQL resources.
    /// </summary>
    private static readonly Assembly Assembly = typeof(SqliteAuditSchemaScripts).Assembly;

    /// <summary>
    ///     The column names required by audit schema version 1 on the records table.
    /// </summary>
    internal static readonly IReadOnlyList<string> Version1RecordsColumns =
    [
        "staged_order",
        "document_key",
        "segment",
        "sequence",
        "previous_hash",
        "hash",
        "hash_scheme",
        "tenant_id",
        "document",
        "staged_at"
    ];

    /// <summary>
    ///     The column names required by audit schema version 1 on the heads table.
    /// </summary>
    internal static readonly IReadOnlyList<string> Version1HeadsColumns =
    [
        "segment",
        "tenant_id",
        "attributes",
        "opened_at",
        "last_sequence",
        "last_hash",
        "document_count",
        "last_checkpoint_sequence",
        "last_checkpoint_at",
        "expired",
        "version"
    ];

    /// <summary>
    ///     The column names required by audit schema version 1 on the checkpoints table.
    /// </summary>
    internal static readonly IReadOnlyList<string> Version1CheckpointsColumns =
    [
        "id",
        "segment",
        "sequence",
        "document_count",
        "hash",
        "hash_scheme",
        "kind",
        "created_at",
        "signature_scheme",
        "signature_value",
        "label",
        "publish_state",
        "publish_attempts",
        "last_publish_error",
        "signatures"
    ];

    /// <summary>
    ///     The SQLite declared column types required on the records table.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> RecordsRequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["staged_order"] = "INTEGER",
            ["document_key"] = "TEXT",
            ["sequence"] = "INTEGER",
            ["document"] = "TEXT",
            ["staged_at"] = "INTEGER"
        };

    /// <summary>
    ///     The SQLite declared column types required on the heads table.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> HeadsRequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["attributes"] = "TEXT",
            ["opened_at"] = "INTEGER",
            ["last_sequence"] = "INTEGER",
            ["document_count"] = "INTEGER",
            ["expired"] = "INTEGER",
            ["version"] = "INTEGER"
        };

    /// <summary>
    ///     The SQLite declared column types required on the checkpoints table.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> CheckpointsRequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["id"] = "TEXT",
            ["sequence"] = "INTEGER",
            ["document_count"] = "INTEGER",
            ["kind"] = "INTEGER",
            ["created_at"] = "INTEGER",
            ["publish_state"] = "INTEGER",
            ["publish_attempts"] = "INTEGER",
            ["signatures"] = "TEXT"
        };

    /// <summary>
    ///     Gets the canonical SQL files shipped with the audit SQLite package.
    /// </summary>
    internal static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            SqliteAuditSchemaSqlPaths.V1Create,
            "Creates the version 1 audit records, heads, and checkpoints tables."),
        new(
            SqliteAuditSchemaSqlPaths.V1EnsureIndexes,
            "Ensures the current audit indexes exist.")
    ];

    /// <summary>
    ///     Gets the schema definition for the audit records table.
    /// </summary>
    internal static SqliteComponentSchemaDefinition RecordsDefinition { get; } = new()
    {
        Component = SqliteSchemaComponents.AuditRecords,
        CurrentSchemaVersion = SqliteAuditSchema.CurrentSchemaVersion,
        VersionColumnSets = [Version1RecordsColumns],
        RequiredColumnDataTypes = RecordsRequiredColumnDataTypes,
        SqlFiles = SqlFiles,
        BuildBaselineCreateScript = static options => BuildBaselineCreateScript(UnwrapOptions(options)),
        BuildEnsureIndexesScript = static options => BuildEnsureIndexesScript(UnwrapOptions(options)),
        BuildCreateScript = static options => BuildCreateScript(UnwrapOptions(options)),
        GetRequiredIndexNames = static options => GetRecordsRequiredIndexNames(UnwrapOptions(options))
    };

    /// <summary>
    ///     Gets the schema definition for the audit segment heads table.
    /// </summary>
    internal static SqliteComponentSchemaDefinition HeadsDefinition { get; } = new()
    {
        Component = SqliteSchemaComponents.AuditHeads,
        CurrentSchemaVersion = SqliteAuditSchema.CurrentSchemaVersion,
        VersionColumnSets = [Version1HeadsColumns],
        RequiredColumnDataTypes = HeadsRequiredColumnDataTypes,
        SqlFiles = SqlFiles,
        BuildBaselineCreateScript = static options => BuildBaselineCreateScript(UnwrapOptions(options)),
        BuildEnsureIndexesScript = static options => BuildEnsureIndexesScript(UnwrapOptions(options)),
        BuildCreateScript = static options => BuildCreateScript(UnwrapOptions(options)),
        GetRequiredIndexNames = static options => GetHeadsRequiredIndexNames(UnwrapOptions(options))
    };

    /// <summary>
    ///     Gets the schema definition for the audit checkpoints table.
    /// </summary>
    internal static SqliteComponentSchemaDefinition CheckpointsDefinition { get; } = new()
    {
        Component = SqliteSchemaComponents.AuditCheckpoints,
        CurrentSchemaVersion = SqliteAuditSchema.CurrentSchemaVersion,
        VersionColumnSets = [Version1CheckpointsColumns],
        RequiredColumnDataTypes = CheckpointsRequiredColumnDataTypes,
        SqlFiles = SqlFiles,
        BuildBaselineCreateScript = static options => BuildBaselineCreateScript(UnwrapOptions(options)),
        BuildEnsureIndexesScript = static options => BuildEnsureIndexesScript(UnwrapOptions(options)),
        BuildCreateScript = static options => BuildCreateScript(UnwrapOptions(options)),
        GetRequiredIndexNames = static options => GetCheckpointsRequiredIndexNames(UnwrapOptions(options))
    };

    /// <summary>
    ///     Creates an <see cref="ISqliteStoreTableOptions" /> wrapper pointing at one physical audit table while
    ///     preserving metadata and validation settings from <paramref name="options" />.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <param name="targetTableName">The physical table name to inspect or version.</param>
    /// <returns>A table options adapter bound to <paramref name="targetTableName" />.</returns>
    internal static ISqliteStoreTableOptions CreateTargetOptions(
        SqliteAuditStoreOptions options,
        string targetTableName)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetTableName);

        return new AuditTargetTableOptions(options)
        {
            TableName = targetTableName,
            MetadataTableName = options.MetadataTableName,
            Logger = options.Logger,
            ValidateIndexesOnStartup = options.ValidateIndexesOnStartup
        };
    }

    /// <summary>
    ///     Builds the full create script for the current audit schema, including metadata DDL and optional triggers.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The rendered create SQL batch.</returns>
    internal static string BuildCreateScript(SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var builder = new StringBuilder();
        builder.AppendLine(SqliteSchemaVersionStore.GetMetadataCreateScript(options));
        builder.AppendLine(BuildBaselineCreateScript(options));
        builder.AppendLine(BuildEnsureIndexesScript(options));

        if (options.EnableAppendOnlyTriggers)
        {
            builder.AppendLine(BuildAppendOnlyTriggersScript(options));
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    ///     Returns the rendered create script for the current audit schema.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The create script.</returns>
    internal static string GetCreateScript(SqliteAuditStoreOptions? options = null)
    {
        options ??= new SqliteAuditStoreOptions();
        options.Validate();
        return BuildCreateScript(options);
    }

    /// <summary>
    ///     Builds the baseline audit create script with rendered identifier placeholders.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The rendered current-version create SQL batch.</returns>
    internal static string BuildBaselineCreateScript(SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return SqliteAuditSchemaSqlLoader.LoadAndRender(
            Assembly,
            SqliteAuditSchemaEmbeddedSql.V1Create,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the script that ensures the current audit indexes exist.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The rendered index ensure SQL batch.</returns>
    internal static string BuildEnsureIndexesScript(SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return SqliteAuditSchemaSqlLoader.LoadAndRender(
            Assembly,
            SqliteAuditSchemaEmbeddedSql.V1EnsureIndexes,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the SQLite script that creates append-only <c>BEFORE UPDATE</c> and <c>BEFORE DELETE</c> triggers
    ///     on the audit records table.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The rendered trigger creation SQL batch.</returns>
    internal static string BuildAppendOnlyTriggersScript(SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var quotedTable = SqliteIdentifier.Quote(options.TableName);
        var updateTrigger = SqliteIdentifier.IndexName(options.TableName, "append_only_update_trg");
        var deleteTrigger = SqliteIdentifier.IndexName(options.TableName, "append_only_delete_trg");

        return $"""
                CREATE TRIGGER IF NOT EXISTS {updateTrigger}
                BEFORE UPDATE ON {quotedTable}
                FOR EACH ROW
                WHEN OLD.sequence > 0
                BEGIN
                    SELECT RAISE(ABORT, 'Audit records are append-only once linked.');
                END;

                CREATE TRIGGER IF NOT EXISTS {deleteTrigger}
                BEFORE DELETE ON {quotedTable}
                FOR EACH ROW
                BEGIN
                    SELECT RAISE(ABORT, 'Audit records are append-only and cannot be deleted.');
                END;
                """;
    }

    /// <summary>
    ///     Returns the unquoted trigger names installed when append-only triggers are enabled.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The required trigger names on the audit records table.</returns>
    internal static IReadOnlyList<string> GetRequiredTriggerNames(SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "append_only_update_trg"),
            SqliteIdentifier.UnquotedIndexName(options.TableName, "append_only_delete_trg")
        ];
    }

    /// <summary>
    ///     Returns the required index names on the records table.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The unquoted index names.</returns>
    internal static IReadOnlyList<string> GetRecordsRequiredIndexNames(SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "sequence_idx"),
            SqliteIdentifier.UnquotedIndexName(options.TableName, "unlinked_idx"),
            SqliteIdentifier.UnquotedIndexName(options.TableName, "tenant_idx")
        ];
    }

    /// <summary>
    ///     Returns the required index names on the heads table.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The unquoted index names.</returns>
    internal static IReadOnlyList<string> GetHeadsRequiredIndexNames(SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return
        [
            SqliteIdentifier.UnquotedIndexName(options.HeadsTableName, "tenant_idx"),
            SqliteIdentifier.UnquotedIndexName(options.HeadsTableName, "opened_idx")
        ];
    }

    /// <summary>
    ///     Returns the required index names on the checkpoints table.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The unquoted index names.</returns>
    internal static IReadOnlyList<string> GetCheckpointsRequiredIndexNames(SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return
        [
            SqliteIdentifier.UnquotedIndexName(options.CheckpointsTableName, "segment_idx"),
            SqliteIdentifier.UnquotedIndexName(options.CheckpointsTableName, "unpublished_idx")
        ];
    }

    /// <summary>
    ///     Builds the placeholder token map used by audit SQL templates.
    /// </summary>
    /// <param name="options">The audit store options.</param>
    /// <returns>The token map keyed by placeholder name without braces.</returns>
    internal static Dictionary<string, string> CreateStoreTokens(SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["QualifiedRecordsTableName"] = SqliteIdentifier.Quote(options.TableName),
            ["QualifiedHeadsTableName"] = SqliteIdentifier.Quote(options.HeadsTableName),
            ["QualifiedCheckpointsTableName"] = SqliteIdentifier.Quote(options.CheckpointsTableName),
            ["RecordsSequenceIndexName"] = SqliteIdentifier.IndexName(options.TableName, "sequence_idx"),
            ["RecordsUnlinkedIndexName"] = SqliteIdentifier.IndexName(options.TableName, "unlinked_idx"),
            ["RecordsTenantIndexName"] = SqliteIdentifier.IndexName(options.TableName, "tenant_idx"),
            ["HeadsTenantIndexName"] = SqliteIdentifier.IndexName(options.HeadsTableName, "tenant_idx"),
            ["HeadsOpenedIndexName"] = SqliteIdentifier.IndexName(options.HeadsTableName, "opened_idx"),
            ["CheckpointsSegmentIndexName"] = SqliteIdentifier.IndexName(
                options.CheckpointsTableName,
                "segment_idx"),
            ["CheckpointsUnpublishedIndexName"] = SqliteIdentifier.IndexName(
                options.CheckpointsTableName,
                "unpublished_idx")
        };
    }

    /// <summary>
    ///     Recovers the full <see cref="SqliteAuditStoreOptions" /> from a target-table wrapper or direct options.
    /// </summary>
    /// <param name="options">The table options passed by <see cref="SqliteSchemaManager" />.</param>
    /// <returns>The underlying <see cref="SqliteAuditStoreOptions" />.</returns>
    private static SqliteAuditStoreOptions UnwrapOptions(ISqliteStoreTableOptions options)
    {
        return options switch
        {
            AuditTargetTableOptions target => target.AuditOptions,
            SqliteAuditStoreOptions auditOptions => auditOptions,
            _ => throw new InvalidOperationException(
                $"Expected '{typeof(SqliteAuditStoreOptions).FullName}' but received '{options.GetType().FullName}'.")
        };
    }

    /// <summary>
    ///     Carries one physical audit table name for <see cref="SqliteSchemaManager" /> while retaining the parent
    ///     <see cref="SqliteAuditStoreOptions" />.
    /// </summary>
    private sealed record AuditTargetTableOptions : SqliteSchemaStoreOptions, ISqliteStoreTableOptions
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="AuditTargetTableOptions" /> class.
        /// </summary>
        /// <param name="auditOptions">The parent audit store options.</param>
        public AuditTargetTableOptions(SqliteAuditStoreOptions auditOptions)
        {
            AuditOptions = auditOptions;
        }

        /// <summary>
        ///     Gets the parent audit store options.
        /// </summary>
        public SqliteAuditStoreOptions AuditOptions { get; }

        /// <summary>
        ///     Gets the physical SQLite table name targeted by this schema check.
        /// </summary>
        public required string TableName { get; init; }
    }
}
