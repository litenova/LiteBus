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
    /// <summary>
    ///     The assembly that embeds saga schema SQL resources.
    /// </summary>
    private static readonly Assembly Assembly = typeof(SqliteSagaSchemaScripts).Assembly;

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
            ["state_json"] = "TEXT",
            ["status"] = "INTEGER",
            ["status_reason"] = "TEXT",
            ["last_applied_message_id"] = "TEXT",
            ["created_at"] = "INTEGER",
            ["updated_at"] = "INTEGER"
        };

    /// <summary>
    ///     Gets the canonical SQL files shipped with the saga SQLite package.
    /// </summary>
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

    /// <summary>
    ///     Gets the schema definition consumed by shared SQLite schema bootstrap helpers.
    /// </summary>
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

    /// <summary>
    ///     Builds the full create script for the current saga schema, including metadata DDL.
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
    ///     Returns the rendered create script for the current saga schema.
    /// </summary>
    /// <param name="options">The saga store options.</param>
    /// <returns>The create script.</returns>
    internal static string GetCreateScript(SqliteSagaStoreOptions? options = null)
    {
        options ??= new SqliteSagaStoreOptions();
        return BuildCreateScript(options);
    }

    /// <summary>
    ///     Builds the baseline saga create script with rendered identifier placeholders.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered current-version create SQL batch.</returns>
    internal static string BuildBaselineCreateScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteSagaSchemaEmbeddedSql.V2Create,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the script that upgrades a version 1 saga table to version 2.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered upgrade SQL batch.</returns>
    internal static string BuildUpgradeToVersion2Script(ISqliteStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteSagaSchemaEmbeddedSql.V2Upgrade,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the script that ensures the current saga indexes exist.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered index ensure SQL batch.</returns>
    internal static string BuildEnsureIndexesScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteSagaSchemaEmbeddedSql.V2EnsureIndexes,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Returns the index names required for the current saga schema.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The required index names for validation.</returns>
    internal static IReadOnlyList<string> GetRequiredIndexNames(ISqliteStoreTableOptions options)
    {
        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "status_idx")
        ];
    }

    /// <summary>
    ///     Builds the placeholder token map used by saga SQL templates.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The token map keyed by placeholder name without braces.</returns>
    private static Dictionary<string, string> CreateStoreTokens(ISqliteStoreTableOptions options)
    {
        var tokens = SqliteSchemaSqlTokens.ForStoreTable(options);
        tokens["CompletedIndexName"] = SqliteIdentifier.IndexName(options.TableName, "completed_idx");
        tokens["StatusIndexName"] = SqliteIdentifier.IndexName(options.TableName, "status_idx");
        return tokens;
    }
}
