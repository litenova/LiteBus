using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite.Exceptions;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Retries transient <c>SQLITE_BUSY</c> (5) and <c>SQLITE_LOCKED</c> (6) faults with bounded exponential backoff
///     and jitter.
/// </summary>
internal static class SqliteRetryExecutor
{
    /// <summary>
    ///     SQLite primary error code indicating the database file is locked (<c>SQLITE_BUSY</c>).
    /// </summary>
    internal const int SqliteBusy = 5;

    /// <summary>
    ///     SQLite primary error code indicating a table in the database is locked (<c>SQLITE_LOCKED</c>).
    /// </summary>
    internal const int SqliteLocked = 6;

    /// <summary>
    ///     Executes an asynchronous operation and retries on transient SQLite lock contention.
    /// </summary>
    /// <typeparam name="T">The return type of the operation.</typeparam>
    /// <param name="operation">The operation to execute.</param>
    /// <param name="options">The pragma and retry options.</param>
    /// <param name="cancellationToken">A token used to cancel waiting.</param>
    /// <returns>The result of <paramref name="operation" />.</returns>
    internal static async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        SqlitePragmaOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(options);

        var maxAttempts = Math.Max(1, options.MaxRetryAttempts + 1);
        var delayMs = Math.Max(1.0, options.InitialRetryDelay.TotalMilliseconds);
        var maxDelayMs = Math.Max(delayMs, options.MaxRetryDelay.TotalMilliseconds);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return await operation(cancellationToken).ConfigureAwait(false);
            }
            catch (SqliteException ex) when (IsTransientLock(ex))
            {
                if (attempt >= maxAttempts)
                {
                    throw new SqliteStorageTimeoutException(
                        $"SQLite remained locked ({ex.SqliteErrorCode}/{ex.SqliteExtendedErrorCode}) after {attempt} attempts.",
                        ex);
                }

                var jitterMs = Random.Shared.NextDouble() * delayMs * 0.5;
                var wait = TimeSpan.FromMilliseconds(Math.Min(maxDelayMs, delayMs + jitterMs));
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                delayMs = Math.Min(maxDelayMs, delayMs * 2.0);
            }
        }
    }

    /// <summary>
    ///     Returns <see langword="true" /> when the exception represents transient SQLite lock contention.
    /// </summary>
    /// <param name="exception">The SQLite exception.</param>
    /// <returns><see langword="true" /> for <c>SQLITE_BUSY</c> or <c>SQLITE_LOCKED</c>; otherwise <see langword="false" />.</returns>
    internal static bool IsTransientLock(SqliteException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.SqliteErrorCode is SqliteBusy or SqliteLocked;
    }
}
