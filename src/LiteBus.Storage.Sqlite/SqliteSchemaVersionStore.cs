using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Reads and writes LiteBus schema version metadata in SQLite.
/// </summary>
internal static class SqliteSchemaVersionStore
{
    /// <summary>
    ///     The assembly that embeds shared SQLite schema metadata SQL resources.
    /// </summary>
    private static readonly Assembly Assembly = typeof(SqliteSchemaVersionStore).Assembly;

    /// <summary>
    ///     Creates the schema version metadata table when it does not exist.
    /// </summary>
    /// <param name="context">The schema operation context.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when the metadata table exists.</returns>
    public static async Task EnsureMetadataTableAsync(
        SqliteSchemaOperationContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Logger.Log(
            SqliteSchemaLogLevel.Debug,
            $"Ensuring metadata table '{context.MetadataTable.TableName}' exists.");

        var sql = GetMetadataCreateScript(context.Options);
        await SqliteSchemaExecutor.ExecuteScriptAsync(
                context.Connection,
                context.Transaction,
                sql,
                context.Logger,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Returns the recorded schema version, or <c>0</c> when no row exists or the metadata table has not been created.
    /// </summary>
    /// <param name="context">The schema operation context.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns>The recorded schema version, or <c>0</c> when no version row exists.</returns>
    public static async Task<int> GetVersionAsync(
        SqliteSchemaOperationContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!await SqliteSchemaInspector.TableExistsAsync(
                    context.Connection,
                    context.Transaction,
                    context.MetadataTable,
                    cancellationToken)
                .ConfigureAwait(false))
        {
            return 0;
        }

        var sql = GetMetadataSelectVersionScript(context.Options);

        using var command = context.Connection.CreateCommand();
        command.Transaction = context.Transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("@component", context.Component);
        command.Parameters.AddWithValue("@schemaName", string.Empty);
        command.Parameters.AddWithValue("@tableName", context.StoreTable.TableName);

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return ConvertVersionResult(result);
    }

    /// <summary>
    ///     Converts a schema version scalar read from the metadata row to a version number.
    /// </summary>
    /// <param name="result">The scalar value read from the metadata row, or <see langword="null" />.</param>
    /// <returns>The recorded schema version, or <c>0</c> when no row exists.</returns>
    internal static int ConvertVersionResult(object? result)
    {
        return result switch
        {
            null => 0,
            DBNull => 0,
            int version => version,
            short version => version,
            long version => checked((int) version),
            decimal version => checked((int) version),
            _ => throw new DurableStorageConfigurationException(
                $"Recorded schema version has unsupported type '{result!.GetType().FullName}'. " +
                "Expected an int, long, short, or decimal value.")
        };
    }

    /// <summary>
    ///     Records the applied schema version for one store table.
    /// </summary>
    /// <param name="context">The schema operation context.</param>
    /// <param name="version">The schema version to record.</param>
    /// <param name="appliedAt">The timestamp stored with the version row.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when the version row is written.</returns>
    public static async Task SetVersionAsync(
        SqliteSchemaOperationContext context,
        int version,
        DateTimeOffset appliedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1, nameof(version));

        context.Logger.Log(
            SqliteSchemaLogLevel.Information,
            $"Recording schema version {version} for {context.Component} table '{context.StoreTable.TableName}'.");

        var sql = GetMetadataUpsertVersionScript(context.Options);

        using var command = context.Connection.CreateCommand();
        command.Transaction = context.Transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("@component", context.Component);
        command.Parameters.AddWithValue("@schemaName", string.Empty);
        command.Parameters.AddWithValue("@tableName", context.StoreTable.TableName);
        command.Parameters.AddWithValue("@version", version);
        command.Parameters.AddWithValue("@appliedAt", SqliteValueEncoding.ToUtcTicks(appliedAt));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Returns the SQL script that creates the schema version metadata table.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered metadata create SQL batch.</returns>
    public static string GetMetadataCreateScript(ISqliteStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteSchemaEmbeddedSql.MetadataCreate,
            SqliteSchemaSqlTokens.ForMetadata(options));
    }

    /// <summary>
    ///     Returns the SQL script that reads one recorded schema version row.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered metadata select SQL batch.</returns>
    internal static string GetMetadataSelectVersionScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteSchemaEmbeddedSql.MetadataSelectVersion,
            SqliteSchemaSqlTokens.ForMetadata(options));
    }

    /// <summary>
    ///     Returns the SQL script that inserts or updates one recorded schema version row.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>The rendered metadata upsert SQL batch.</returns>
    internal static string GetMetadataUpsertVersionScript(ISqliteStoreTableOptions options)
    {
        return SqliteSqlScriptLoader.LoadAndRender(
            Assembly,
            SqliteSchemaEmbeddedSql.MetadataUpsertVersion,
            SqliteSchemaSqlTokens.ForMetadata(options));
    }
}
