using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Builds recurring occurrence schema SQL scripts and supplies the component definition used by
///     <see cref="PostgreSqlSchemaManager" />.
/// </summary>
internal static class PostgreSqlRecurringOccurrenceSchemaScripts
{
    private static readonly Assembly Assembly = typeof(PostgreSqlRecurringOccurrenceSchemaScripts).Assembly;

    /// <summary>
    ///     The column names version 1 introduced on the occurrence table.
    /// </summary>
    /// <remarks>
    ///     Version 1 of the recurring schema shipped only the leases table, so the occurrence table has no version 1
    ///     columns. The empty set keeps version inference honest: a table carrying the version 2 columns infers version
    ///     2, and a table missing any of them infers version 1 and fails bootstrap with a drift error.
    /// </remarks>
    internal static readonly IReadOnlyList<string> Version1Columns = [];

    internal static readonly IReadOnlyList<string> Version2Columns =
    [
        "occurrence_key",
        "loop_name",
        "tenant_id",
        "scheduled_at",
        "recorded_at"
    ];

    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns,
        Version2Columns
    ];

    /// <summary>
    ///     The database column types required by the current recurring occurrence schema.
    /// </summary>
    /// <remarks>
    ///     The key stays <c>text</c> so occurrence keys are never truncated, and both instants stay
    ///     <c>timestamp with time zone</c> so a <c>timestamp without time zone</c> column cannot silently shift the
    ///     scheduled instants catch-up decisions compare. Names follow <c>information_schema.columns.data_type</c>.
    /// </remarks>
    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["occurrence_key"] = "text",
            ["scheduled_at"] = "timestamp with time zone",
            ["recorded_at"] = "timestamp with time zone"
        };

    internal static IReadOnlyList<PostgreSqlSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            PostgreSqlRecurringOccurrenceSchemaSqlPaths.V2Create,
            "Creates the version 2 recurring occurrences table with the occurrence key as primary key."),
        new(
            PostgreSqlRecurringOccurrenceSchemaSqlPaths.V2EnsureIndexes,
            "Ensures the current recurring occurrence indexes exist.")
    ];

    /// <summary>
    ///     Gets the schema definition consumed by shared PostgreSQL schema bootstrap helpers.
    /// </summary>
    /// <remarks>
    ///     The definition carries no upgrade scripts: the occurrence table is new in version 2, so there is no version 1
    ///     occurrence table to migrate. Deployments upgrading from version 1 create the table through the baseline
    ///     create script during ensure.
    /// </remarks>
    internal static PostgreSqlComponentSchemaDefinition Definition { get; } = new()
    {
        Component = PostgreSqlRecurringOccurrenceSchema.ComponentName,
        CurrentSchemaVersion = PostgreSqlRecurringOccurrenceSchema.CurrentSchemaVersion,
        VersionColumnSets = VersionColumnSets,
        RequiredColumnDataTypes = RequiredColumnDataTypes,
        SqlFiles = SqlFiles,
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

    internal static string BuildBaselineCreateScript(IPostgreSqlStoreTableOptions options)
    {
        return PostgreSqlSqlScriptLoader.LoadAndRender(
            Assembly,
            PostgreSqlRecurringOccurrenceSchemaEmbeddedSql.V2Create,
            CreateStoreTokens(options));
    }

    internal static string BuildEnsureIndexesScript(IPostgreSqlStoreTableOptions options)
    {
        return PostgreSqlSqlScriptLoader.LoadAndRender(
            Assembly,
            PostgreSqlRecurringOccurrenceSchemaEmbeddedSql.V2EnsureIndexes,
            CreateStoreTokens(options));
    }

    internal static IReadOnlyList<string> GetRequiredIndexNames(IPostgreSqlStoreTableOptions options)
    {
        return
        [
            PostgreSqlIdentifier.UnquotedIndexName(options.TableName, "lookup_idx")
        ];
    }

    internal static string CreateLockKey(IPostgreSqlStoreTableOptions options)
    {
        return $"litebus:{PostgreSqlRecurringOccurrenceSchema.ComponentName}:{options.SchemaName}:{options.TableName}";
    }

    private static Dictionary<string, string> CreateStoreTokens(IPostgreSqlStoreTableOptions options)
    {
        var tokens = PostgreSqlSchemaSqlTokens.ForStoreTable(options);
        tokens["QualifiedOccurrenceTableName"] = PostgreSqlIdentifier.Qualify(options.SchemaName, options.TableName);
        tokens["OccurrenceLookupIndexName"] = PostgreSqlIdentifier.IndexName(options.TableName, "lookup_idx");
        return tokens;
    }
}
