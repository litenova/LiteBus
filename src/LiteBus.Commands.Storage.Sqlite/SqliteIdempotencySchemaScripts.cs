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
    /// <summary>
    ///     The assembly that embeds idempotency schema SQL resources.
    /// </summary>
    private static readonly Assembly Assembly = typeof(SqliteIdempotencySchemaScripts).Assembly;

    /// <summary>
    ///     The column names required by idempotency schema version 1.
    /// </summary>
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

    /// <summary>
    ///     The ordered column groups introduced by each idempotency schema version.
    /// </summary>
    internal static readonly IReadOnlyList<IReadOnlyList<string>> VersionColumnSets =
    [
        Version1Columns
    ];

    /// <summary>
    ///     The database column types required by the current idempotency schema.
    /// </summary>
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

    /// <summary>
    ///     Gets the canonical SQL files shipped with the idempotency SQLite package.
    /// </summary>
    internal static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles { get; } =
    [
        new(
            SqliteIdempotencySchemaSqlPaths.V1Create,
            "Creates the current idempotency keys table with the key as primary key."),
        new(
            SqliteIdempotencySchemaSqlPaths.V1EnsureIndexes,
            "Ensures the current idempotency indexes exist.")
    ];

    /// <summary>
    ///     Gets the schema definition consumed by shared SQLite schema bootstrap helpers.
    /// </summary>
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

    /// <summary>
    ///     Builds the full create script for the current idempotency schema, including metadata DDL.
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
    ///     Returns the rendered create script for the current idempotency schema.
    /// </summary>
    /// <param name="options">The idempotency store options.</param>
    /// <returns>The create script.</returns>
    internal static string GetCreateScript(SqliteIdempotencyStoreOptions? options = null)
    {
        options ??= new SqliteIdempotencyStoreOptions();
        return BuildCreateScript(options);
    }

    /// <summary>
    ///     Builds the baseline idempotency create script with rendered identifier placeholders.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered current-version create SQL batch.</returns>
    internal static string BuildBaselineCreateScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteIdempotencySchemaEmbeddedSql.V1Create,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Builds the script that ensures the current idempotency indexes exist.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered index ensure SQL batch.</returns>
    internal static string BuildEnsureIndexesScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteIdempotencySchemaEmbeddedSql.V1EnsureIndexes,
            CreateStoreTokens(options));
    }

    /// <summary>
    ///     Returns the index names required for the current idempotency schema.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The required index names for validation.</returns>
    internal static IReadOnlyList<string> GetRequiredIndexNames(ISqliteStoreTableOptions options)
    {
        return
        [
            SqliteIdentifier.UnquotedIndexName(options.TableName, "completed_idx")
        ];
    }

    /// <summary>
    ///     Builds the placeholder token map used by idempotency SQL templates.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The token map keyed by placeholder name without braces.</returns>
    private static Dictionary<string, string> CreateStoreTokens(ISqliteStoreTableOptions options)
    {
        var tokens = SqliteSchemaSqlTokens.ForStoreTable(options);
        tokens["CompletedIndexName"] = SqliteIdentifier.IndexName(options.TableName, "completed_idx");
        return tokens;
    }
}
