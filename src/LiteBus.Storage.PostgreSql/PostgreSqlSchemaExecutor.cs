using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     Executes schema SQL scripts and writes optional log entries.
/// </summary>
internal static class PostgreSqlSchemaExecutor
{
    internal static async Task ExecuteScriptAsync(
        NpgsqlConnection connection,
        string sql,
        IPostgreSqlSchemaLogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentNullException.ThrowIfNull(logger);

        logger.Log(PostgreSqlSchemaLogLevel.Debug, "Executing PostgreSQL schema script batch.");

        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<bool> TableExistsAsync(
        NpgsqlConnection connection,
        string schemaName,
        string tableName,
        CancellationToken cancellationToken)
    {
        return await PostgreSqlSchemaInspector.TableExistsAsync(connection, schemaName, tableName, cancellationToken)
            .ConfigureAwait(false);
    }
}
