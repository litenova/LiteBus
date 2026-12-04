using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Builds outbox schema SQL scripts and supplies the component definition used by
///     <see cref="SqliteSchemaManager" />.
/// </summary>
internal static class SqliteOutboxSchemaScripts
{
    /// <summary>
    ///     The assembly that embeds outbox schema SQL resources.
    /// </summary>
    private static readonly Assembly Assembly = typeof(SqliteOutboxSchemaScripts).Assembly;

    /// <summary>
    ///     The column names required by outbox schema version 1.
    /// </summary>
    internal static readonly IReadOnlyList<string> Version1Columns =
    [
        "message_id",
        "contract_name",
        "contract_version",
        "payload",
        "topic",
        "handler",
        "created_at",
        "visible_after",
        "status",
        "attempt_count",
        "lease_owner",
        "lease_expires_at",
        "last_error",
        "correlation_id",
        "causation_id",
        "tenant_id",
        "idempotency_key",
        "trace_context",
        "published_at",
        "last_attempted_at",
        "first_failed_at",
        "dead_lettered_at",
        "last_lease_owner",
        "error_type",
        "lease_generation"
    ];

    /// <summary>
    ///     The ordered column groups introduced by each outbox schema version.
    /// </summary>
    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns
    ];

    /// <summary>
    ///     The database column types required by the current outbox schema.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["payload"] = "TEXT",
            ["lease_generation"] = "BIGINT"
        };

    /// <summary>
    ///     Gets the canonical SQL files shipped with the outbox SQLite package.
    /// </summary>
    internal static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            SqliteOutboxSchemaSqlPaths.V1Create,
            "Creates the current outbox table and indexes for a new installation."),
        new(
            SqliteOutboxSchemaSqlPaths.V1EnsureIndexes,
            "Ensures the current outbox indexes exist.")
    ];

    /// <summary>
    ///     Gets the schema definition consumed by shared SQLite schema bootstrap helpers.
    /// </summary>
    internal static SqliteComponentSchemaDefinition Definition { get; } = new()
    {
        Component = SqliteSchemaComponents.Outbox,
        CurrentSchemaVersion = SqliteOutboxSchema.CurrentSchemaVersion,
        VersionColumnSets = VersionColumnSets,
        RequiredColumnDataTypes = RequiredColumnDataTypes,
        SqlFiles = SqlFiles,
        BuildBaselineCreateScript = BuildBaselineCreateScript,
        BuildEnsureIndexesScript = BuildEnsureIndexesScript,
        BuildCreateScript = BuildCreateScript,
        GetRequiredIndexNames = GetRequiredIndexNames
    };

    /// <summary>
    ///     Builds the full create script for the current outbox schema, including metadata DDL.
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
    ///     Builds the baseline outbox create script with rendered identifier placeholders.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered current-version create SQL batch.</returns>
    internal static string BuildBaselineCreateScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteOutboxSchemaEmbeddedSql.V1Create,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the script that ensures the current outbox indexes exist.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered index ensure SQL batch.</returns>
    internal static string BuildEnsureIndexesScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteOutboxSchemaEmbeddedSql.V1EnsureIndexes,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Returns the index names required for the current outbox schema.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The required index names for validation.</returns>
    internal static IReadOnlyList<string> GetRequiredIndexNames(ISqliteStoreTableOptions options)
    {
        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "idempotency_idx"),
            SqliteIdentifier.UnquotedIndexName(options.TableName, "lease_idx"),
            SqliteIdentifier.UnquotedIndexName(options.TableName, "topic_idx")
        ];
    }

    /// <summary>
    ///     Builds the placeholder token map used by outbox SQL templates.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The token map keyed by placeholder name without braces.</returns>
    private static Dictionary<string, string> CreateStoreTokens(ISqliteStoreTableOptions options)
    {
        var tokens = SqliteSchemaSqlTokens.ForStoreTable(options);
        tokens["LeaseIndexName"] = SqliteIdentifier.IndexName(options.TableName, "lease_idx");
        tokens["TopicIndexName"] = SqliteIdentifier.IndexName(options.TableName, "topic_idx");
        tokens["IdempotencyIndexName"] = SqliteIdentifier.IndexName(options.TableName, "idempotency_idx");
        return tokens;
    }
}
