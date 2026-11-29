using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Validates SQLite table shape against expected LiteBus schema versions.
/// </summary>
internal static class SqliteSchemaInspector
{
    /// <summary>
    ///     The assembly that embeds shared SQLite schema inspection SQL resources.
    /// </summary>
    private static readonly Assembly Assembly = typeof(SqliteSchemaInspector).Assembly;

    /// <summary>
    ///     Returns <see langword="true" /> when the table exists in the database.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="table">The table reference to inspect.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns><see langword="true" /> when the table exists; otherwise <see langword="false" />.</returns>
    public static Task<bool> TableExistsAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        SqliteTableReference table,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(table);
        return TableExistsAsync(connection, transaction, table.TableName, cancellationToken);
    }

    /// <summary>
    ///     Returns <see langword="true" /> when the table exists in the database.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="tableName">The unquoted table name.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns><see langword="true" /> when the table exists; otherwise <see langword="false" />.</returns>
    public static async Task<bool> TableExistsAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string tableName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);

        var sql = SqliteSqlScriptLoader.Load(Assembly, SqliteSchemaEmbeddedSql.InspectorTableExists);

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("@tableName", tableName);

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture) != 0;
    }

    /// <summary>
    ///     Returns <see langword="true" /> when the named index exists on the table.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="table">The table reference to inspect.</param>
    /// <param name="indexName">The unquoted index name.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns><see langword="true" /> when the index exists; otherwise <see langword="false" />.</returns>
    public static async Task<bool> IndexExistsAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        SqliteTableReference table,
        string indexName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(indexName);

        var sql = SqliteSqlScriptLoader.Load(Assembly, SqliteSchemaEmbeddedSql.InspectorIndexExists);

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("@tableName", table.TableName);
        command.Parameters.AddWithValue("@indexName", indexName);

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture) != 0;
    }

    /// <summary>
    ///     Returns the set of column names defined on the table.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="table">The table reference to inspect.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns>The column names present on the table.</returns>
    public static async Task<HashSet<string>> GetColumnNamesAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        SqliteTableReference table,
        CancellationToken cancellationToken)
    {
        var dataTypes = await GetColumnDataTypesAsync(connection, transaction, table, cancellationToken)
            .ConfigureAwait(false);
        return new HashSet<string>(dataTypes.Keys, StringComparer.Ordinal);
    }

    /// <summary>
    ///     Returns the declared SQLite column type for each column defined on the table.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="table">The table reference to inspect.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns>The declared column types keyed by column name.</returns>
    internal static async Task<IReadOnlyDictionary<string, string>> GetColumnDataTypesAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        SqliteTableReference table,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(table);

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info({table.QuotedName});";

        var dataTypes = new Dictionary<string, string>(StringComparer.Ordinal);

        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var name = reader.GetString(1);
            var type = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
            dataTypes[name] = type.ToUpperInvariant();
        }

        return dataTypes;
    }

    /// <summary>
    ///     Returns the highest schema version inferred from the columns present on the table.
    /// </summary>
    /// <param name="columns">The column names present on the table.</param>
    /// <param name="versionColumns">The ordered column groups introduced by each schema version.</param>
    /// <returns>The highest schema version whose required columns are all present.</returns>
    public static int InferVersionFromColumns(IReadOnlyCollection<string> columns, IReadOnlyList<IReadOnlyList<string>> versionColumns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(versionColumns);

        var inferredVersion = 0;

        for (var index = 0; index < versionColumns.Count; index++)
        {
            var requiredColumns = versionColumns[index];

            foreach (var requiredColumn in requiredColumns)
            {
                if (!ContainsColumn(columns, requiredColumn))
                {
                    return inferredVersion;
                }
            }

            inferredVersion = index + 1;
        }

        return inferredVersion;
    }

    /// <summary>
    ///     Validates that all required columns for the supplied schema version exist.
    /// </summary>
    /// <param name="columns">The column names present on the table.</param>
    /// <param name="requiredColumns">The columns required for the target schema version.</param>
    /// <param name="missingColumns">The required columns that are absent from the table.</param>
    public static void ValidateRequiredColumns(
        IReadOnlyCollection<string> columns,
        IReadOnlyList<string> requiredColumns,
        out IReadOnlyList<string> missingColumns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(requiredColumns);

        List<string> missing = [];

        foreach (var requiredColumn in requiredColumns)
        {
            if (!ContainsColumn(columns, requiredColumn))
            {
                missing.Add(requiredColumn);
            }
        }

        missingColumns = missing;
    }

    /// <summary>
    ///     Finds required columns whose declared type does not match the current schema contract.
    /// </summary>
    /// <param name="actualDataTypes">The actual column types keyed by column name.</param>
    /// <param name="requiredDataTypes">The required column types keyed by column name.</param>
    /// <returns>Descriptions of each missing or mismatched required column type.</returns>
    internal static IReadOnlyList<string> GetColumnDataTypeMismatches(
        IReadOnlyDictionary<string, string> actualDataTypes,
        IReadOnlyDictionary<string, string> requiredDataTypes)
    {
        ArgumentNullException.ThrowIfNull(actualDataTypes);
        ArgumentNullException.ThrowIfNull(requiredDataTypes);

        List<string> mismatches = [];

        foreach (var required in requiredDataTypes)
        {
            if (!actualDataTypes.TryGetValue(required.Key, out var actual))
            {
                mismatches.Add($"{required.Key} is missing");
                continue;
            }

            if (!string.Equals(actual, required.Value.ToUpperInvariant(), StringComparison.Ordinal))
            {
                mismatches.Add($"{required.Key} expected {required.Value} but found {actual}");
            }
        }

        return mismatches;
    }

    /// <summary>
    ///     Returns the cumulative column set required through the requested schema version.
    /// </summary>
    /// <param name="versionColumnSets">The ordered column groups introduced by each schema version.</param>
    /// <param name="version">The target schema version.</param>
    /// <returns>The required column names for versions 1 through <paramref name="version" />.</returns>
    internal static IReadOnlyList<string> GetRequiredColumns(
        IReadOnlyList<IReadOnlyList<string>> versionColumnSets,
        int version)
    {
        ArgumentNullException.ThrowIfNull(versionColumnSets);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1, nameof(version));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(version, versionColumnSets.Count, nameof(version));

        List<string> columns = [];

        for (var index = 0; index < version; index++)
        {
            columns.AddRange(versionColumnSets[index]);
        }

        return columns;
    }

    /// <summary>
    ///     Returns <see langword="true" /> when the column name exists in the supplied collection.
    /// </summary>
    /// <param name="columns">The column names present on the table.</param>
    /// <param name="requiredColumn">The column name to locate.</param>
    /// <returns><see langword="true" /> when present; otherwise <see langword="false" />.</returns>
    private static bool ContainsColumn(IReadOnlyCollection<string> columns, string requiredColumn)
    {
        foreach (var column in columns)
        {
            if (string.Equals(column, requiredColumn, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
