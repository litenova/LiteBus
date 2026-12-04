using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Builds recurring occurrence schema SQL scripts and supplies the component definition used by
///     <see cref="SqliteSchemaManager" />.
/// </summary>
internal static class SqliteRecurringOccurrenceSchemaScripts
{
    /// <summary>
    ///     The assembly that embeds recurring occurrence schema SQL resources.
    /// </summary>
    private static readonly Assembly Assembly = typeof(SqliteRecurringOccurrenceSchemaScripts).Assembly;

    /// <summary>
    ///     The column names introduced by recurring occurrence schema version 1.
    /// </summary>
    internal static readonly IReadOnlyList<string> Version1Columns =
    [
        "occurrence_key",
        "loop_name",
        "tenant_id",
        "scheduled_at",
        "recorded_at"
    ];

    /// <summary>
    ///     The ordered column groups introduced by each recurring occurrence schema version.
    /// </summary>
    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns
    ];

    /// <summary>
    ///     The database column types required by the current recurring occurrence schema.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["occurrence_key"] = "TEXT",
            ["loop_name"] = "TEXT",
            ["tenant_id"] = "TEXT",
            ["scheduled_at"] = "BIGINT",
            ["recorded_at"] = "BIGINT"
        };

    /// <summary>
    ///     Gets the canonical occurrence SQL files shipped with the recurring SQLite package.
    /// </summary>
    internal static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            SqliteRecurringOccurrenceSchemaSqlPaths.V1Create,
            "Creates the version 1 recurring occurrences table with the occurrence key as primary key."),
        new(
            SqliteRecurringOccurrenceSchemaSqlPaths.V1EnsureIndexes,
            "Ensures the current recurring occurrence indexes exist.")
    ];

    /// <summary>
    ///     Gets the schema definition consumed by shared SQLite schema bootstrap helpers.
    /// </summary>
    internal static SqliteComponentSchemaDefinition Definition { get; } = new()
    {
        Component = SqliteRecurringOccurrenceSchema.ComponentName,
        CurrentSchemaVersion = SqliteRecurringOccurrenceSchema.CurrentSchemaVersion,
        VersionColumnSets = VersionColumnSets,
        RequiredColumnDataTypes = RequiredColumnDataTypes,
        SqlFiles = SqlFiles,
        BuildBaselineCreateScript = BuildBaselineCreateScript,
        BuildEnsureIndexesScript = BuildEnsureIndexesScript,
        BuildCreateScript = BuildCreateScript,
        GetRequiredIndexNames = GetRequiredIndexNames
    };

    /// <summary>
    ///     Builds the full create script for the current recurring occurrence schema, including metadata DDL.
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
    ///     Builds the baseline recurring occurrence create script with rendered identifier placeholders.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered current-version create SQL batch.</returns>
    internal static string BuildBaselineCreateScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteRecurringOccurrenceSchemaEmbeddedSql.V1Create,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the script that ensures the current recurring occurrence indexes exist.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered index ensure SQL batch.</returns>
    internal static string BuildEnsureIndexesScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteRecurringOccurrenceSchemaEmbeddedSql.V1EnsureIndexes,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Returns the index names required for the current recurring occurrence schema.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The required index names for validation.</returns>
    internal static IReadOnlyList<string> GetRequiredIndexNames(ISqliteStoreTableOptions options)
    {
        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "lookup_idx")
        ];
    }

    /// <summary>
    ///     Builds the placeholder token map used by recurring occurrence SQL templates.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The token map keyed by placeholder name without braces.</returns>
    private static Dictionary<string, string> CreateStoreTokens(ISqliteStoreTableOptions options)
    {
        var tokens = SqliteSchemaSqlTokens.ForStoreTable(options);
        tokens["QualifiedOccurrenceTableName"] = SqliteIdentifier.Quote(options.TableName);
        tokens["OccurrenceLookupIndexName"] = SqliteIdentifier.IndexName(options.TableName, "lookup_idx");
        return tokens;
    }
}
