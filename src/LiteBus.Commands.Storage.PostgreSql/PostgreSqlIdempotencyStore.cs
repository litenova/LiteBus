using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.Commands.Storage.PostgreSql;

/// <summary>
///     Claims idempotency keys by inserting rows on the primary key in PostgreSQL.
/// </summary>
/// <remarks>
///     <para>
///         A claim inserts the key and lets the storage engine refuse the duplicate. A landed insert is
///         <see cref="IdempotencyClaim.Granted(string)" />. A duplicate against an applied row is
///         <see cref="IdempotencyClaim.AlreadyCompleted(string?)" /> with the stored payload, or
///         <see cref="IdempotencyClaim.FingerprintMismatch" /> when both fingerprints are set and differ. A duplicate
///         against a row still waiting to settle is <see cref="IdempotencyClaim.InFlight" />.
///     </para>
///     <para>
///         An unsettled claim expires after <see cref="PostgreSqlIdempotencyStoreOptions.ClaimTimeout" />. The next
///         caller takes the expired row over and is granted it, and the takeover compares the <c>claimed_at</c> value
///         it read, so two racing takeovers cannot both win. Every grant carries a token fenced into the row: a
///         completion or release lands only while the row still carries that token, so a settle after a takeover is a
///         no-op. Completing a key the caller does not hold inserts nothing.
///     </para>
///     <para>
///         Nothing here expires an applied key. Retention belongs to the application: purge applied rows with a
///         retention job once repeats stop being plausible, using <c>completed_at</c> as the cutoff.
///     </para>
///     <para>
///         Each call runs on its own connection, separate from the application's unit of work, so the claim is not
///         atomic with the change the handler applies. A crash between the claim commit and the handler commit leaves
///         the key claimed for work that never happened. Commands whose handler joins an application transaction
///         should claim through that same unit of work; this store suits commands applied without one. The store
///         implements <see cref="ISeparatelyCommittedIdempotencyStore" />, so LiteBus settles its keys after the unit
///         of work commits.
///     </para>
/// </remarks>
public sealed class PostgreSqlIdempotencyStore : ISeparatelyCommittedIdempotencyStore
{
    private readonly TimeSpan _claimTimeout;

    private readonly NpgsqlDataSource _dataSource;

    private readonly string _tableName;

    /// <summary>
    ///     Creates a store that claims idempotency keys by inserting rows on the PostgreSQL data source.
    /// </summary>
    /// <param name="dataSource">The data source claim statements open connections from.</param>
    /// <param name="options">
    ///     The table, schema bootstrap, and claim timeout options. When <see langword="null" />, default options apply.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="options" /> carries a claim timeout that is zero or negative.
    /// </exception>
    public PostgreSqlIdempotencyStore(
        NpgsqlDataSource dataSource,
        PostgreSqlIdempotencyStoreOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        options ??= new PostgreSqlIdempotencyStoreOptions();
        options.Validate();

        _dataSource = dataSource;
        _claimTimeout = options.ClaimTimeout;
        _tableName = PostgreSqlIdentifier.Qualify(options.SchemaName, options.TableName);
    }

    /// <inheritdoc />
    public async Task<IdempotencyClaim> TryClaimAsync(string key, string? fingerprint, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        // The insert is the atomic claim. A refused insert reads the winner; a winner that vanished between the two
        // was released concurrently, so the loop claims the freed key instead of reporting a conflict for a row that
        // no longer exists.
        while (true)
        {
            var claimToken = Guid.NewGuid().ToString("N");

            var insertSql = $"""
                             INSERT INTO {_tableName} (idempotency_key, fingerprint, is_completed, claim_token)
                             VALUES (@key, @fingerprint, false, @claimToken)
                             ON CONFLICT DO NOTHING;
                             """;

            using var insertCommand = new NpgsqlCommand(insertSql, connection);
            insertCommand.Parameters.AddWithValue("key", key);
            insertCommand.Parameters.AddWithValue("fingerprint", (object?) fingerprint ?? DBNull.Value);
            insertCommand.Parameters.AddWithValue("claimToken", claimToken);
            var inserted = await insertCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            if (inserted == 1)
            {
                return IdempotencyClaim.Granted(claimToken);
            }

            string? payload;
            bool isCompleted;
            string? storedFingerprint;
            DateTimeOffset claimedAt;
            bool isExpired;

            {
                var selectSql = $"""
                                 SELECT payload, is_completed, fingerprint, claimed_at,
                                     claimed_at < now() - @timeout AS is_expired
                                 FROM {_tableName}
                                 WHERE idempotency_key = @key
                                 LIMIT 1;
                                 """;

                using var selectCommand = new NpgsqlCommand(selectSql, connection);
                selectCommand.Parameters.AddWithValue("key", key);
                selectCommand.Parameters.AddWithValue("timeout", _claimTimeout);
                using var reader = await selectCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                payload = reader.IsDBNull(0) ? null : reader.GetString(0);
                isCompleted = reader.GetBoolean(1);
                storedFingerprint = reader.IsDBNull(2) ? null : reader.GetString(2);
                claimedAt = reader.GetFieldValue<DateTimeOffset>(3);
                isExpired = reader.GetBoolean(4);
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

            if (!isExpired)
            {
                return IdempotencyClaim.InFlight;
            }

            // The takeover refreshes the expired claim only when the row still carries the claimed_at this caller
            // read. A caller that lost the race to another takeover, a completion, or a release updates nothing and
            // loops back to read what the winner left. The new token fences the refreshed claim, so the superseded
            // claimant's late settle no longer matches.
            var takeoverToken = Guid.NewGuid().ToString("N");

            var takeoverSql = $"""
                               UPDATE {_tableName}
                               SET fingerprint = @fingerprint, claimed_at = now(), claim_token = @claimToken
                               WHERE idempotency_key = @key
                                   AND is_completed = false
                                   AND claimed_at = @claimedAt;
                               """;

            using var takeoverCommand = new NpgsqlCommand(takeoverSql, connection);
            takeoverCommand.Parameters.AddWithValue("key", key);
            takeoverCommand.Parameters.AddWithValue("fingerprint", (object?) fingerprint ?? DBNull.Value);
            takeoverCommand.Parameters.AddWithValue("claimToken", takeoverToken);
            takeoverCommand.Parameters.AddWithValue("claimedAt", claimedAt);
            var taken = await takeoverCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            if (taken == 1)
            {
                return IdempotencyClaim.Granted(takeoverToken);
            }
        }
    }

    /// <inheritdoc />
    public async Task CompleteAsync(string key, string claimToken, string? payload, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(claimToken);

        // Only the holder completes. A completion carrying a token the row no longer carries after a takeover updates
        // nothing instead of marking the new claimant's work applied, and a completion for a missing key inserts
        // nothing instead of leaving an applied row with no fingerprint behind.
        var sql = $"""
                   UPDATE {_tableName}
                   SET payload = @payload, is_completed = true, completed_at = now()
                   WHERE idempotency_key = @key
                       AND claim_token = @claimToken;
                   """;

        using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("key", key);
        command.Parameters.AddWithValue("claimToken", claimToken);
        command.Parameters.AddWithValue("payload", (object?) payload ?? DBNull.Value);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ReleaseAsync(string key, string claimToken, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(claimToken);

        // Only an unsettled claim still carrying the token is removed. A completed record is never deleted here, so
        // a release racing a completion cannot turn an applied key back into a claimable one, and a late release from
        // a superseded claimant cannot free the new claimant's live claim.
        var sql = $"""
                   DELETE FROM {_tableName}
                   WHERE idempotency_key = @key
                       AND is_completed = false
                       AND claim_token = @claimToken;
                   """;

        using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("key", key);
        command.Parameters.AddWithValue("claimToken", claimToken);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
