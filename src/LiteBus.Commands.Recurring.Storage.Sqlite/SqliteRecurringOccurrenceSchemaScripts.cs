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
    private static readonly Assembly Assembly = typeof(SqliteRecurringOccurrenceSchemaScripts).Assembly;

    internal static readonly IReadOnlyList<string> Version1Columns =
    [
        "occurrence_key",
        "loop_name",
        "tenant_id",
        "scheduled_at",
        "recorded_at"
    ];

    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns
    ];

    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["occurrence_key"] = "TEXT",
            ["loop_name"] = "TEXT",
            ["tenant_id"] = "TEXT",
            ["scheduled_at"] = "BIGINT",
            ["recorded_at"] = "BIGINT"
        };

    internal static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            SqliteRecurringOccurrenceSchemaSqlPaths.V1Create,
            "Creates the version 1 recurring occurrences table with the occurrence key as primary key."),
        new(
            SqliteRecurringOccurrenceSchemaSqlPaths.V1EnsureIndexes,
            "Ensures the current recurring occurrence indexes exist.")
    ];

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
            SqliteRecurringOccurrenceSchemaEmbeddedSql.V1Create,
            CreateStoreTokens(options));
    }

    internal static string BuildEnsureIndexesScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteRecurringOccurrenceSchemaEmbeddedSql.V1EnsureIndexes,
            CreateStoreTokens(options));
    }

    internal static IReadOnlyList<string> GetRequiredIndexNames(ISqliteStoreTableOptions options)
    {
        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "lookup_idx")
        ];
    }

    private static Dictionary<string, string> CreateStoreTokens(ISqliteStoreTableOptions options)
    {
        var tokens = SqliteSchemaSqlTokens.ForStoreTable(options);
        tokens["QualifiedOccurrenceTableName"] = SqliteIdentifier.Quote(options.TableName);
        tokens["OccurrenceLookupIndexName"] = SqliteIdentifier.IndexName(options.TableName, "lookup_idx");
        return tokens;
    }
}
