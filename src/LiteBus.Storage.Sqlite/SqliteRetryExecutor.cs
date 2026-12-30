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
    internal const int SqliteBusy = 5;

    internal const int SqliteLocked = 6;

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

    internal static bool IsTransientLock(SqliteException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.SqliteErrorCode is SqliteBusy or SqliteLocked;
    }
}
