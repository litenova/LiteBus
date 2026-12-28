using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     Builds saga schema SQL scripts and supplies the component definition used by
///     <see cref="PostgreSqlSchemaManager" />.
/// </summary>
internal static class PostgreSqlSagaSchemaScripts
{
    private static readonly Assembly Assembly = typeof(PostgreSqlSagaSchemaScripts).Assembly;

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
            ["state_json"] = "jsonb",
            ["status"] = "integer",
            ["status_reason"] = "text",
            ["last_applied_message_id"] = "uuid"
        };

    internal static IReadOnlyList<PostgreSqlSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            PostgreSqlSagaSchemaSqlPaths.V2Create,
            "Creates the version 2 saga instances table with lifecycle state columns and tenant-scoped primary key."),
        new(
            PostgreSqlSagaSchemaSqlPaths.V2EnsureIndexes,
            "Ensures the current saga indexes exist, including the lifecycle state index."),
        new(
            PostgreSqlSagaSchemaSqlPaths.V2Upgrade,
            "Upgrades a version 1 saga instances table to version 2 by backfilling lifecycle state from the version 1 completion flag and dropping it.")
    ];

    internal static PostgreSqlComponentSchemaDefinition Definition { get; } = new()
    {
        Component = PostgreSqlSchemaComponents.Saga,
        CurrentSchemaVersion = PostgreSqlSagaSchema.CurrentSchemaVersion,
        VersionColumnSets = VersionColumnSets,
        RequiredColumnDataTypes = RequiredColumnDataTypes,
        SqlFiles = SqlFiles,
        UpgradeScripts =
        [
            new PostgreSqlSchemaUpgradeScript(
                2,
                PostgreSqlSagaSchemaSqlPaths.V2Upgrade,
                BuildUpgradeToVersion2Script)
        ],
        BuildBaselineCreateScript = BuildBaselineCreateScript,
        BuildEnsureIndexesScript = BuildEnsureIndexesScript,
        BuildCreateScript = BuildCreateScript,
        CreateLockKey = CreateLockKey,
        GetRequiredIndexNames = GetRequiredIndexNames
    };

    internal static string BuildCreateScript(IPostgreSqlStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var builder = new StringBuilder();
        builder.AppendLine(PostgreSqlSchemaVersionStore.GetMetadataCreateScript(options));
        builder.AppendLine(BuildBaselineCreateScript(options));
        builder.AppendLine(BuildEnsureIndexesScript(options));
        return builder.ToString().TrimEnd();
    }

    internal static string GetCreateScript(PostgreSqlSagaStoreOptions? options = null)
    {
        options ??= new PostgreSqlSagaStoreOptions();
        return BuildCreateScript(options);
    }

    internal static string BuildBaselineCreateScript(IPostgreSqlStoreTableOptions options)
    {
        return PostgreSqlSqlScriptLoader.LoadAndRender(
            Assembly,
            PostgreSqlSagaSchemaEmbeddedSql.V2Create,
            CreateStoreTokens(options));
    }

    internal static string BuildUpgradeToVersion2Script(IPostgreSqlStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return PostgreSqlSqlScriptLoader.LoadAndRender(
            Assembly,
            PostgreSqlSagaSchemaEmbeddedSql.V2Upgrade,
            CreateStoreTokens(options));
    }

    internal static string BuildEnsureIndexesScript(IPostgreSqlStoreTableOptions options)
    {
        return PostgreSqlSqlScriptLoader.LoadAndRender(
            Assembly,
            PostgreSqlSagaSchemaEmbeddedSql.V2EnsureIndexes,
            CreateStoreTokens(options));
    }

    internal static IReadOnlyList<string> GetRequiredIndexNames(IPostgreSqlStoreTableOptions options)
    {
        return
        [
            PostgreSqlIdentifier.UnquotedIndexName(options.TableName, "status_idx")
        ];
    }

    internal static string CreateLockKey(IPostgreSqlStoreTableOptions options)
    {
        return $"litebus:{PostgreSqlSchemaComponents.Saga}:{options.SchemaName}:{options.TableName}";
    }

    private static Dictionary<string, string> CreateStoreTokens(IPostgreSqlStoreTableOptions options)
    {
        var tokens = PostgreSqlSchemaSqlTokens.ForStoreTable(options);
        tokens["CompletedIndexName"] = PostgreSqlIdentifier.IndexName(options.TableName, "completed_idx");
        tokens["StatusIndexName"] = PostgreSqlIdentifier.IndexName(options.TableName, "status_idx");
        return tokens;
    }
}
