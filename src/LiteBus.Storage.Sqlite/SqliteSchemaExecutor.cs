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
    /// <summary>
    ///     Executes one schema SQL batch against an open SQLite connection.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="sql">The SQL batch to execute.</param>
    /// <param name="logger">The schema logger.</param>
    /// <param name="cancellationToken">A token used to cancel execution.</param>
    /// <returns>A task that completes when the batch finishes executing.</returns>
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
