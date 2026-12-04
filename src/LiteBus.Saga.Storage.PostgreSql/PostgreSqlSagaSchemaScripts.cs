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
    /// <summary>
    ///     The assembly that embeds saga schema SQL resources.
    /// </summary>
    private static readonly Assembly Assembly = typeof(PostgreSqlSagaSchemaScripts).Assembly;

    /// <summary>
    ///     The column names required by saga schema version 1 that persist into version 2. The version 1
    ///     <c>is_completed</c> flag is not listed: the version 2 upgrade backfills <c>status</c> from it and
    ///     drops the column, so the completed lifecycle state is the only stored completion fact.
    /// </summary>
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

    /// <summary>
    ///     The column names introduced by saga schema version 2.
    /// </summary>
    internal static readonly IReadOnlyList<string> Version2Columns =
    [
        "status",
        "status_reason"
    ];

    /// <summary>
    ///     The ordered column groups introduced by each saga schema version.
    /// </summary>
    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns,
        Version2Columns
    ];

    /// <summary>
    ///     The database column types required by the current saga schema.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["state_json"] = "jsonb",
            ["status"] = "integer",
            ["status_reason"] = "text",
            ["last_applied_message_id"] = "uuid"
        };

    /// <summary>
    ///     Gets the canonical SQL files shipped with the saga PostgreSQL package.
    /// </summary>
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

    /// <summary>
    ///     Gets the schema definition consumed by shared PostgreSQL schema bootstrap helpers.
    /// </summary>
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

    /// <summary>
    ///     Builds the full create script for the current saga schema, including metadata DDL.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered create SQL batch.</returns>
    internal static string BuildCreateScript(IPostgreSqlStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var builder = new StringBuilder();
        builder.AppendLine(PostgreSqlSchemaVersionStore.GetMetadataCreateScript(options));
        builder.AppendLine(BuildBaselineCreateScript(options));
        builder.AppendLine(BuildEnsureIndexesScript(options));
        return builder.ToString().TrimEnd();
    }

    /// <summary>
    ///     Returns the rendered create script for the current saga schema.
    /// </summary>
    /// <param name="options">The saga store options.</param>
    /// <returns>The create script.</returns>
    internal static string GetCreateScript(PostgreSqlSagaStoreOptions? options = null)
    {
        options ??= new PostgreSqlSagaStoreOptions();
        return BuildCreateScript(options);
    }

    /// <summary>
    ///     Builds the baseline saga create script with rendered identifier placeholders.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered current-version create SQL batch.</returns>
    internal static string BuildBaselineCreateScript(IPostgreSqlStoreTableOptions options)
    {
        return PostgreSqlSqlScriptLoader.LoadAndRender(
            Assembly,
            PostgreSqlSagaSchemaEmbeddedSql.V2Create,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the script that upgrades a version 1 saga table to version 2.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered upgrade SQL batch.</returns>
    internal static string BuildUpgradeToVersion2Script(IPostgreSqlStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return PostgreSqlSqlScriptLoader.LoadAndRender(
            Assembly,
            PostgreSqlSagaSchemaEmbeddedSql.V2Upgrade,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the script that ensures the current saga indexes exist.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered index ensure SQL batch.</returns>
    internal static string BuildEnsureIndexesScript(IPostgreSqlStoreTableOptions options)
    {
        return PostgreSqlSqlScriptLoader.LoadAndRender(
            Assembly,
            PostgreSqlSagaSchemaEmbeddedSql.V2EnsureIndexes,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Returns the index names required for the current saga schema.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The required index names for validation.</returns>
    internal static IReadOnlyList<string> GetRequiredIndexNames(IPostgreSqlStoreTableOptions options)
    {
        return
        [
            PostgreSqlIdentifier.UnquotedIndexName(options.TableName, "status_idx")
        ];
    }

    /// <summary>
    ///     Creates the advisory lock key used during saga schema bootstrap.
    /// </summary>
    /// <param name="options">The store table options that identify the saga table.</param>
    /// <returns>The stable advisory lock key.</returns>
    internal static string CreateLockKey(IPostgreSqlStoreTableOptions options)
    {
        return $"litebus:{PostgreSqlSchemaComponents.Saga}:{options.SchemaName}:{options.TableName}";
    }

    /// <summary>
    ///     Builds the placeholder token map used by saga SQL templates.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The token map keyed by placeholder name without braces.</returns>
    private static Dictionary<string, string> CreateStoreTokens(IPostgreSqlStoreTableOptions options)
    {
        var tokens = PostgreSqlSchemaSqlTokens.ForStoreTable(options);
        tokens["CompletedIndexName"] = PostgreSqlIdentifier.IndexName(options.TableName, "completed_idx");
        tokens["StatusIndexName"] = PostgreSqlIdentifier.IndexName(options.TableName, "status_idx");
        return tokens;
    }
}
