using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Builds inbox schema SQL scripts and supplies the component definition used by
///     <see cref="SqliteSchemaManager" />.
/// </summary>
internal static class SqliteInboxSchemaScripts
{
    /// <summary>
    ///     The assembly that embeds inbox schema SQL resources.
    /// </summary>
    private static readonly Assembly Assembly = typeof(SqliteInboxSchemaScripts).Assembly;

    /// <summary>
    ///     The column names required by inbox schema version 1.
    /// </summary>
    internal static readonly IReadOnlyList<string> Version1Columns =
    [
        "message_id",
        "contract_name",
        "contract_version",
        "payload",
        "created_at",
        "visible_after",
        "attempt_count",
        "status",
        "idempotency_key",
        "lease_owner",
        "lease_expires_at",
        "last_error",
        "correlation_id",
        "causation_id",
        "tenant_id",
        "trace_context",
        "completed_at",
        "last_attempted_at",
        "first_failed_at",
        "dead_lettered_at",
        "last_lease_owner",
        "error_type",
        "lease_generation"
    ];

    /// <summary>
    ///     The ordered column groups introduced by each inbox schema version.
    /// </summary>
    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns
    ];

    /// <summary>
    ///     The database column types required by the current inbox schema.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["payload"] = "TEXT",
            ["lease_generation"] = "INTEGER"
        };

    /// <summary>
    ///     Gets the canonical SQL files shipped with the inbox SQLite package.
    /// </summary>
    internal static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            SqliteInboxSchemaSqlPaths.V1Create,
            "Creates the current inbox table and indexes for a new installation."),
        new(
            SqliteInboxSchemaSqlPaths.V1EnsureIndexes,
            "Ensures the current inbox indexes exist.")
    ];

    /// <summary>
    ///     Gets the schema definition consumed by shared SQLite schema bootstrap helpers.
    /// </summary>
    internal static SqliteComponentSchemaDefinition Definition { get; } = new()
    {
        Component = SqliteSchemaComponents.Inbox,
        CurrentSchemaVersion = SqliteInboxSchema.CurrentSchemaVersion,
        VersionColumnSets = VersionColumnSets,
        RequiredColumnDataTypes = RequiredColumnDataTypes,
        SqlFiles = SqlFiles,
        BuildBaselineCreateScript = BuildBaselineCreateScript,
        BuildEnsureIndexesScript = BuildEnsureIndexesScript,
        BuildCreateScript = BuildCreateScript,
        GetRequiredIndexNames = GetRequiredIndexNames
    };

    /// <summary>
    ///     Builds the full create script for the current inbox schema, including metadata DDL.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered create SQL batch.</returns>
    internal static string BuildCreateScript(ISqliteStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var builder = new StringBuilder();
        builder.AppendLine(SqliteSchemaVersionStore.GetMetadataCreateScript(options));
        builder.AppendLine(BuildBaselineCreateScript(options));
        builder.AppendLine(BuildEnsureIndexesScript(options));
        return builder.ToString().TrimEnd();
    }

    /// <summary>
    ///     Builds the baseline inbox create script with rendered identifier placeholders.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered current-version create SQL batch.</returns>
    internal static string BuildBaselineCreateScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteInboxSchemaEmbeddedSql.V1Create,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the script that ensures the current inbox indexes exist.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered index ensure SQL batch.</returns>
    internal static string BuildEnsureIndexesScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteInboxSchemaEmbeddedSql.V1EnsureIndexes,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Returns the index names required for the current inbox schema.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The required index names for validation.</returns>
    internal static IReadOnlyList<string> GetRequiredIndexNames(ISqliteStoreTableOptions options)
    {
        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "idempotency_key_uidx"),
            SqliteIdentifier.UnquotedIndexName(options.TableName, "lease_idx")
        ];
    }

    /// <summary>
    ///     Builds the placeholder token map used by inbox SQL templates.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The token map keyed by placeholder name without braces.</returns>
    private static Dictionary<string, string> CreateStoreTokens(ISqliteStoreTableOptions options)
    {
        var tokens = SqliteSchemaSqlTokens.ForStoreTable(options);
        tokens["IdempotencyIndexName"] = SqliteIdentifier.IndexName(options.TableName, "idempotency_key_uidx");
        tokens["LeaseIndexName"] = SqliteIdentifier.IndexName(options.TableName, "lease_idx");
        return tokens;
    }
}
