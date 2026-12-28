using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Builds recurring lease schema SQL scripts and supplies the component definition used by
///     <see cref="PostgreSqlSchemaManager" />.
/// </summary>
internal static class PostgreSqlRecurringLeaseSchemaScripts
{
    private static readonly Assembly Assembly = typeof(PostgreSqlRecurringLeaseSchemaScripts).Assembly;

    internal static readonly IReadOnlyList<string> Version1Columns =
    [
        "lease_name",
        "holder",
        "acquired_at",
        "expires_at",
        "renewed_at"
    ];

    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns
    ];

    internal static readonly IReadOnlyDictionary<string, string> RequiredColumnDataTypes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["holder"] = "text"
        };

    internal static IReadOnlyList<PostgreSqlSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            PostgreSqlRecurringLeaseSchemaSqlPaths.V1Create,
            "Creates the version 1 recurring leases table with the lease name as primary key."),
        new(
            PostgreSqlRecurringLeaseSchemaSqlPaths.V1EnsureIndexes,
            "Ensures the current recurring lease indexes exist.")
    ];

    internal static PostgreSqlComponentSchemaDefinition Definition { get; } = new()
    {
        Component = PostgreSqlRecurringLeaseSchema.ComponentName,
        CurrentSchemaVersion = PostgreSqlRecurringLeaseSchema.CurrentSchemaVersion,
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

    internal static string GetCreateScript(PostgreSqlRecurringLeaseOptions? options = null)
    {
        options ??= new PostgreSqlRecurringLeaseOptions();
        return BuildCreateScript(options);
    }

    internal static string BuildBaselineCreateScript(IPostgreSqlStoreTableOptions options)
    {
        return PostgreSqlSqlScriptLoader.LoadAndRender(
            Assembly,
            PostgreSqlRecurringLeaseSchemaEmbeddedSql.V1Create,
            CreateStoreTokens(options));
    }

    internal static string BuildEnsureIndexesScript(IPostgreSqlStoreTableOptions options)
    {
        return PostgreSqlSqlScriptLoader.LoadAndRender(
            Assembly,
            PostgreSqlRecurringLeaseSchemaEmbeddedSql.V1EnsureIndexes,
            CreateStoreTokens(options));
    }

    internal static IReadOnlyList<string> GetRequiredIndexNames(IPostgreSqlStoreTableOptions options)
    {
        return
        [
            PostgreSqlIdentifier.UnquotedIndexName(options.TableName, "expires_idx")
        ];
    }

    internal static string CreateLockKey(IPostgreSqlStoreTableOptions options)
    {
        return $"litebus:{PostgreSqlRecurringLeaseSchema.ComponentName}:{options.SchemaName}:{options.TableName}";
    }

    private static Dictionary<string, string> CreateStoreTokens(IPostgreSqlStoreTableOptions options)
    {
        var tokens = PostgreSqlSchemaSqlTokens.ForStoreTable(options);
        tokens["ExpiresIndexName"] = PostgreSqlIdentifier.IndexName(options.TableName, "expires_idx");
        return tokens;
    }
}
