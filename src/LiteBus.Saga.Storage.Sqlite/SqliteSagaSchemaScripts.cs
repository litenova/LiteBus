using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Builds saga schema SQL scripts and supplies the component definition used by
///     <see cref="SqliteSchemaManager" />.
/// </summary>
internal static class SqliteSagaSchemaScripts
{
    private static readonly Assembly Assembly = typeof(SqliteSagaSchemaScripts).Assembly;

    internal static readonly IReadOnlyList<string> Version1Columns =
    [
        "correlation_id",
        "saga_type",
        "tenant_id",
        "state_json",
        "optimistic_lock_version",
        "last_applied_message_id",
        "created_at",
        "updated_at"
    ];

    internal static readonly IReadOnlyList<string> Version2Columns =
    [
        "status",
        "status_reason"
    ];

    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns,
        Version2Columns
    ];

    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["state_json"] = "TEXT",
            ["status"] = "INTEGER",
            ["status_reason"] = "TEXT",
            ["last_applied_message_id"] = "TEXT",
            ["created_at"] = "INTEGER",
            ["updated_at"] = "INTEGER"
        };

    internal static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            SqliteSagaSchemaSqlPaths.V2Create,
            "Creates the version 2 saga instances table with lifecycle state columns and tenant-scoped primary key."),
        new(
            SqliteSagaSchemaSqlPaths.V2EnsureIndexes,
            "Ensures the current saga indexes exist, including the lifecycle state index."),
        new(
            SqliteSagaSchemaSqlPaths.V2Upgrade,
            "Upgrades a version 1 saga instances table to version 2 by backfilling lifecycle state from the version 1 completion flag and dropping it.")
    ];

    internal static SqliteComponentSchemaDefinition Definition { get; } = new()
    {
        Component = SqliteSchemaComponents.Saga,
        CurrentSchemaVersion = SqliteSagaSchema.CurrentSchemaVersion,
        VersionColumnSets = VersionColumnSets,
        RequiredColumnDataTypes = RequiredColumnDataTypes,
        SqlFiles = SqlFiles,
        UpgradeScripts =
        [
            new SqliteSchemaUpgradeScript(
                2,
                SqliteSagaSchemaSqlPaths.V2Upgrade,
                BuildUpgradeToVersion2Script)
        ],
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

    internal static string GetCreateScript(SqliteSagaStoreOptions? options = null)
    {
        options ??= new SqliteSagaStoreOptions();
        return BuildCreateScript(options);
    }

    internal static string BuildBaselineCreateScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteSagaSchemaEmbeddedSql.V2Create,
            CreateStoreTokens(options));
    }

    internal static string BuildUpgradeToVersion2Script(ISqliteStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteSagaSchemaEmbeddedSql.V2Upgrade,
            CreateStoreTokens(options));
    }

    internal static string BuildEnsureIndexesScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteSagaSchemaEmbeddedSql.V2EnsureIndexes,
            CreateStoreTokens(options));
    }

    internal static IReadOnlyList<string> GetRequiredIndexNames(ISqliteStoreTableOptions options)
    {
        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "status_idx")
        ];
    }

    private static Dictionary<string, string> CreateStoreTokens(ISqliteStoreTableOptions options)
    {
        var tokens = SqliteSchemaSqlTokens.ForStoreTable(options);
        tokens["CompletedIndexName"] = SqliteIdentifier.IndexName(options.TableName, "completed_idx");
        tokens["StatusIndexName"] = SqliteIdentifier.IndexName(options.TableName, "status_idx");
        return tokens;
    }
}
