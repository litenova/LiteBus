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
    private static readonly Assembly Assembly = typeof(SqliteOutboxSchemaScripts).Assembly;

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

    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns
    ];

    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["payload"] = "TEXT",
            ["lease_generation"] = "BIGINT"
        };

    internal static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            SqliteOutboxSchemaSqlPaths.V1Create,
            "Creates the current outbox table and indexes for a new installation."),
        new(
            SqliteOutboxSchemaSqlPaths.V1EnsureIndexes,
            "Ensures the current outbox indexes exist.")
    ];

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

    internal static string BuildCreateScript(ISqliteStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var builder = new StringBuilder();
        builder.AppendLine(SqliteSchemaVersionStore.GetMetadataCreateScript(options));
        builder.AppendLine(BuildBaselineCreateScript(options));
        builder.AppendLine(BuildEnsureIndexesScript(options));
        return builder.ToString().TrimEnd();
    }

    internal static string BuildBaselineCreateScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteOutboxSchemaEmbeddedSql.V1Create,
            CreateStoreTokens(options));
    }

    internal static string BuildEnsureIndexesScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteOutboxSchemaEmbeddedSql.V1EnsureIndexes,
            CreateStoreTokens(options));
    }

    internal static IReadOnlyList<string> GetRequiredIndexNames(ISqliteStoreTableOptions options)
    {
        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "idempotency_idx"),
            SqliteIdentifier.UnquotedIndexName(options.TableName, "lease_idx"),
            SqliteIdentifier.UnquotedIndexName(options.TableName, "topic_idx")
        ];
    }

    private static Dictionary<string, string> CreateStoreTokens(ISqliteStoreTableOptions options)
    {
        var tokens = SqliteSchemaSqlTokens.ForStoreTable(options);
        tokens["LeaseIndexName"] = SqliteIdentifier.IndexName(options.TableName, "lease_idx");
        tokens["TopicIndexName"] = SqliteIdentifier.IndexName(options.TableName, "topic_idx");
        tokens["IdempotencyIndexName"] = SqliteIdentifier.IndexName(options.TableName, "idempotency_idx");
        return tokens;
    }
}
