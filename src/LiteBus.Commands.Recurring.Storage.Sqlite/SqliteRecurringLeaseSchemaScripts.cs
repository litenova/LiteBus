using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Builds recurring lease schema SQL scripts and supplies the component definition used by
///     <see cref="SqliteSchemaManager" />.
/// </summary>
internal static class SqliteRecurringLeaseSchemaScripts
{
    /// <summary>
    ///     The assembly that embeds recurring lease schema SQL resources.
    /// </summary>
    private static readonly Assembly Assembly = typeof(SqliteRecurringLeaseSchemaScripts).Assembly;

    /// <summary>
    ///     The column names required by recurring lease schema version 1.
    /// </summary>
    internal static readonly IReadOnlyList<string> Version1Columns =
    [
        "lease_name",
        "holder",
        "acquired_at",
        "expires_at",
        "renewed_at"
    ];

    /// <summary>
    ///     The ordered column groups introduced by each recurring lease schema version.
    /// </summary>
    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns
    ];

    /// <summary>
    ///     The database column types required by the current recurring lease schema.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["lease_name"] = "TEXT",
            ["holder"] = "TEXT",
            ["acquired_at"] = "BIGINT",
            ["expires_at"] = "BIGINT",
            ["renewed_at"] = "BIGINT"
        };

    /// <summary>
    ///     Gets the canonical SQL files shipped with the recurring SQLite package.
    /// </summary>
    internal static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            SqliteRecurringLeaseSchemaSqlPaths.V1Create,
            "Creates the version 1 recurring leases table with the lease name as primary key."),
        new(
            SqliteRecurringLeaseSchemaSqlPaths.V1EnsureIndexes,
            "Ensures the current recurring lease indexes exist.")
    ];

    /// <summary>
    ///     Gets the schema definition consumed by shared SQLite schema bootstrap helpers.
    /// </summary>
    internal static SqliteComponentSchemaDefinition Definition { get; } = new()
    {
        Component = SqliteRecurringLeaseSchema.ComponentName,
        CurrentSchemaVersion = SqliteRecurringLeaseSchema.CurrentSchemaVersion,
        VersionColumnSets = VersionColumnSets,
        RequiredColumnDataTypes = RequiredColumnDataTypes,
        SqlFiles = SqlFiles,
        BuildBaselineCreateScript = BuildBaselineCreateScript,
        BuildEnsureIndexesScript = BuildEnsureIndexesScript,
        BuildCreateScript = BuildCreateScript,
        GetRequiredIndexNames = GetRequiredIndexNames
    };

    /// <summary>
    ///     Builds the full create script for the current recurring lease schema, including metadata DDL.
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
    ///     Returns the rendered create script for the current recurring lease schema.
    /// </summary>
    /// <param name="options">The recurring lease options.</param>
    /// <returns>The create script.</returns>
    internal static string GetCreateScript(SqliteRecurringLeaseOptions? options = null)
    {
        options ??= new SqliteRecurringLeaseOptions();
        return BuildCreateScript(options);
    }

    /// <summary>
    ///     Builds the baseline recurring lease create script with rendered identifier placeholders.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered current-version create SQL batch.</returns>
    internal static string BuildBaselineCreateScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteRecurringLeaseSchemaEmbeddedSql.V1Create,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the script that ensures the current recurring lease indexes exist.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered index ensure SQL batch.</returns>
    internal static string BuildEnsureIndexesScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteRecurringLeaseSchemaEmbeddedSql.V1EnsureIndexes,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Returns the index names required for the current recurring lease schema.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The required index names for validation.</returns>
    internal static IReadOnlyList<string> GetRequiredIndexNames(ISqliteStoreTableOptions options)
    {
        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "expires_idx")
        ];
    }

    /// <summary>
    ///     Builds the placeholder token map used by recurring lease SQL templates.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The token map keyed by placeholder name without braces.</returns>
    private static Dictionary<string, string> CreateStoreTokens(ISqliteStoreTableOptions options)
    {
        var tokens = SqliteSchemaSqlTokens.ForStoreTable(options);
        tokens["ExpiresIndexName"] = SqliteIdentifier.IndexName(options.TableName, "expires_idx");
        return tokens;
    }
}
