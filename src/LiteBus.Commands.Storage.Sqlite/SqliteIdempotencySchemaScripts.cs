using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Builds idempotency schema SQL scripts and supplies the component definition used by
///     <see cref="SqliteSchemaManager" />.
/// </summary>
internal static class SqliteIdempotencySchemaScripts
{
    private static readonly Assembly Assembly = typeof(SqliteIdempotencySchemaScripts).Assembly;

    internal static readonly IReadOnlyList<string> Version1Columns =
    [
        "idempotency_key",
        "payload",
        "fingerprint",
        "is_completed",
        "claimed_at",
        "completed_at",
        "claim_token"
    ];

    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns
    ];

    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["idempotency_key"] = "TEXT",
            ["payload"] = "TEXT",
            ["fingerprint"] = "TEXT",
            ["is_completed"] = "INTEGER",
            ["claimed_at"] = "BIGINT",
            ["completed_at"] = "BIGINT",
            ["claim_token"] = "TEXT"
        };

    internal static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            SqliteIdempotencySchemaSqlPaths.V1Create,
            "Creates the current idempotency keys table with the key as primary key."),
        new(
            SqliteIdempotencySchemaSqlPaths.V1EnsureIndexes,
            "Ensures the current idempotency indexes exist.")
    ];

    internal static SqliteComponentSchemaDefinition Definition { get; } = new()
    {
        Component = SqliteIdempotencySchema.ComponentName,
        CurrentSchemaVersion = SqliteIdempotencySchema.CurrentSchemaVersion,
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

    internal static string GetCreateScript(SqliteIdempotencyStoreOptions? options = null)
    {
        options ??= new SqliteIdempotencyStoreOptions();
        return BuildCreateScript(options);
    }

    internal static string BuildBaselineCreateScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteIdempotencySchemaEmbeddedSql.V1Create,
            CreateStoreTokens(options));
    }

    internal static string BuildEnsureIndexesScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteIdempotencySchemaEmbeddedSql.V1EnsureIndexes,
            CreateStoreTokens(options));
    }

    internal static IReadOnlyList<string> GetRequiredIndexNames(ISqliteStoreTableOptions options)
    {
        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "completed_idx")
        ];
    }

    private static Dictionary<string, string> CreateStoreTokens(ISqliteStoreTableOptions options)
    {
        var tokens = SqliteSchemaSqlTokens.ForStoreTable(options);
        tokens["CompletedIndexName"] = SqliteIdentifier.IndexName(options.TableName, "completed_idx");
        return tokens;
    }
}
