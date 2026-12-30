using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Executes SQLite schema SQL batches and writes optional log entries.
/// </summary>
internal static class SqliteSchemaExecutor
{
    internal static async Task ExecuteScriptAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        ISqliteSchemaLogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentNullException.ThrowIfNull(logger);

        logger.Log(SqliteSchemaLogLevel.Debug, "Executing SQLite schema script batch.");

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
