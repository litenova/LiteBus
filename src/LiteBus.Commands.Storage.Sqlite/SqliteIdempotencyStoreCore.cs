using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Shared SQLite idempotency SQL operations executed inside an active <c>BEGIN IMMEDIATE</c> transaction.
/// </summary>
internal static class SqliteIdempotencyStoreCore
{
    /// <summary>
    ///     Attempts to claim an idempotency key inside the supplied SQLite transaction.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active <c>BEGIN IMMEDIATE</c> transaction.</param>
    /// <param name="tableName">The quoted idempotency keys table name.</param>
    /// <param name="claimTimeout">How long an unsettled claim blocks its key before takeover.</param>
    /// <param name="timeProvider">The clock used to timestamp claims and evaluate expiration.</param>
    /// <param name="key">The scoped idempotency key.</param>
    /// <param name="fingerprint">The optional request fingerprint.</param>
    /// <param name="cancellationToken">A token that cancels the database operations.</param>
    /// <returns>The claim outcome.</returns>
    internal static async Task<IdempotencyClaim> TryClaimAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        TimeSpan claimTimeout,
        TimeProvider timeProvider,
        string key,
        string? fingerprint,
        CancellationToken cancellationToken)
    {
        // The insert is the atomic claim. A refused insert reads the existing row; a row that vanished between the two
        // was released concurrently, so the loop retries instead of reporting a conflict for a deleted key.
        while (true)
        {
            var nowTicks = SqliteValueEncoding.ToUtcTicks(timeProvider.GetUtcNow());
            var claimToken = SqliteValueEncoding.FormatGuid(Guid.NewGuid());

            var insertSql = $"""
                             INSERT INTO {tableName} (idempotency_key, payload, fingerprint, is_completed, claimed_at, claim_token)
                             VALUES (@key, NULL, @fingerprint, 0, @claimedAt, @claimToken)
                             ON CONFLICT (idempotency_key) DO NOTHING;
                             """;

            using (var insertCommand = connection.CreateCommand())
            {
                insertCommand.Transaction = transaction;
                insertCommand.CommandText = insertSql;
                insertCommand.Parameters.AddWithValue("@key", key);
                insertCommand.Parameters.AddWithValue("@fingerprint", (object?) fingerprint ?? DBNull.Value);
                insertCommand.Parameters.AddWithValue("@claimedAt", nowTicks);
                insertCommand.Parameters.AddWithValue("@claimToken", claimToken);

                var inserted = await insertCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                if (inserted == 1)
                {
                    return IdempotencyClaim.Granted(claimToken);
                }
            }

            string? payload;
            bool isCompleted;
            string? storedFingerprint;
            long claimedAtTicks;

            {
                var selectSql = $"""
                                 SELECT payload, is_completed, fingerprint, claimed_at
                                 FROM {tableName}
                                 WHERE idempotency_key = @key
                                 LIMIT 1;
                                 """;

                using var selectCommand = connection.CreateCommand();
                selectCommand.Transaction = transaction;
                selectCommand.CommandText = selectSql;
                selectCommand.Parameters.AddWithValue("@key", key);

                using var reader = await selectCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                payload = reader.IsDBNull(0) ? null : reader.GetString(0);
                isCompleted = reader.GetInt64(1) != 0;
                storedFingerprint = reader.IsDBNull(2) ? null : reader.GetString(2);
                claimedAtTicks = reader.GetInt64(3);
            }

            if (isCompleted)
            {
                if (storedFingerprint is not null
                    && fingerprint is not null
                    && !string.Equals(storedFingerprint, fingerprint, StringComparison.Ordinal))
                {
                    return IdempotencyClaim.FingerprintMismatch;
                }

                return IdempotencyClaim.AlreadyCompleted(payload);
            }

            if (nowTicks - claimedAtTicks <= claimTimeout.Ticks)
            {
                return IdempotencyClaim.InFlight;
            }

            var takeoverToken = SqliteValueEncoding.FormatGuid(Guid.NewGuid());
            var takeoverSql = $"""
                               UPDATE {tableName}
                               SET fingerprint = @fingerprint,
                                   claimed_at = @nowTicks,
                                   claim_token = @claimToken
                               WHERE idempotency_key = @key
                                 AND is_completed = 0
                                 AND claimed_at = @claimedAtTicks;
                               """;

            using var takeoverCommand = connection.CreateCommand();
            takeoverCommand.Transaction = transaction;
            takeoverCommand.CommandText = takeoverSql;
            takeoverCommand.Parameters.AddWithValue("@key", key);
            takeoverCommand.Parameters.AddWithValue("@fingerprint", (object?) fingerprint ?? DBNull.Value);
            takeoverCommand.Parameters.AddWithValue("@nowTicks", nowTicks);
            takeoverCommand.Parameters.AddWithValue("@claimToken", takeoverToken);
            takeoverCommand.Parameters.AddWithValue("@claimedAtTicks", claimedAtTicks);

            var taken = await takeoverCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (taken == 1)
            {
                return IdempotencyClaim.Granted(takeoverToken);
            }
        }
    }

    /// <summary>
    ///     Marks an active claim completed inside the supplied SQLite transaction.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active <c>BEGIN IMMEDIATE</c> transaction.</param>
    /// <param name="tableName">The quoted idempotency keys table name.</param>
    /// <param name="timeProvider">The clock used to record completion time.</param>
    /// <param name="key">The scoped idempotency key.</param>
    /// <param name="claimToken">The token fencing the granted claim.</param>
    /// <param name="payload">The optional serialized replay payload.</param>
    /// <param name="cancellationToken">A token that cancels the write.</param>
    /// <returns>A task representing the asynchronous write.</returns>
    internal static async Task CompleteAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        TimeProvider timeProvider,
        string key,
        string claimToken,
        string? payload,
        CancellationToken cancellationToken)
    {
        var completedAtTicks = SqliteValueEncoding.ToUtcTicks(timeProvider.GetUtcNow());

        var sql = $"""
                   UPDATE {tableName}
                   SET payload = @payload,
                       is_completed = 1,
                       completed_at = @completedAtTicks
                   WHERE idempotency_key = @key
                     AND claim_token = @claimToken;
                   """;

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@claimToken", claimToken);
        command.Parameters.AddWithValue("@payload", (object?) payload ?? DBNull.Value);
        command.Parameters.AddWithValue("@completedAtTicks", completedAtTicks);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Releases an unsettled claim matching the supplied token inside the supplied SQLite transaction.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active <c>BEGIN IMMEDIATE</c> transaction.</param>
    /// <param name="tableName">The quoted idempotency keys table name.</param>
    /// <param name="key">The scoped idempotency key.</param>
    /// <param name="claimToken">The token fencing the granted claim.</param>
    /// <param name="cancellationToken">A token that cancels the write.</param>
    /// <returns>A task representing the asynchronous write.</returns>
    internal static async Task ReleaseAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        string key,
        string claimToken,
        CancellationToken cancellationToken)
    {
        var sql = $"""
                   DELETE FROM {tableName}
                   WHERE idempotency_key = @key
                     AND is_completed = 0
                     AND claim_token = @claimToken;
                   """;

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@claimToken", claimToken);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
