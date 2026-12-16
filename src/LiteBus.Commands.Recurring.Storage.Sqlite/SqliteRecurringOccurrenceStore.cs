using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Records recurring loop occurrences as durable rows in a SQLite table.
/// </summary>
/// <remarks>
///     <para>
///         Each recording is one insert into <c>litebus_recurring_occurrences</c> under <c>BEGIN IMMEDIATE</c> that does
///         nothing when the occurrence key already exists, so two replicas or passes racing to record the same
///         occurrence agree on the first writer. Timestamps are stored as UTC ticks (<c>BIGINT</c>).
///     </para>
/// </remarks>
public sealed class SqliteRecurringOccurrenceStore : IRecurringOccurrenceStore
{
    /// <summary>
    ///     The SQLite connection factory used to execute occurrence store statements.
    /// </summary>
    private readonly SqliteConnectionFactory _connectionFactory;

    /// <summary>
    ///     The quoted occurrences table name built from lease options at construction time.
    /// </summary>
    private readonly string _tableName;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteRecurringOccurrenceStore" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The occurrence table and schema bootstrap options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">
    ///     The occurrence table name in <paramref name="options" /> is <see langword="null" />, empty, or whitespace.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     The lease timing values in <paramref name="options" /> are invalid; see
    ///     <see cref="SqliteRecurringLeaseOptions.Validate" />.
    /// </exception>
    public SqliteRecurringOccurrenceStore(
        SqliteConnectionFactory connectionFactory,
        SqliteRecurringLeaseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteRecurringLeaseOptions();
        options.Validate();

        _connectionFactory = connectionFactory;
        _tableName = SqliteIdentifier.Quote(options.OccurrenceTableName);
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryRecordAsync(RecurringOccurrence occurrence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        ArgumentException.ThrowIfNullOrWhiteSpace(occurrence.LoopName);
        ArgumentException.ThrowIfNullOrWhiteSpace(occurrence.OccurrenceKey);

        var sql = $"""
                   INSERT INTO {_tableName} (occurrence_key, loop_name, tenant_id, scheduled_at, recorded_at)
                   VALUES (@occurrenceKey, @loopName, @tenantId, @scheduledAt, @recordedAt)
                   ON CONFLICT (occurrence_key) DO NOTHING
                   RETURNING occurrence_key;
                   """;

        var recorded = await _connectionFactory.ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                command.Parameters.AddWithValue("@occurrenceKey", occurrence.OccurrenceKey);
                command.Parameters.AddWithValue("@loopName", occurrence.LoopName);
                command.Parameters.AddWithValue("@tenantId", (object?) occurrence.TenantId ?? DBNull.Value);
                command.Parameters.AddWithValue("@scheduledAt", SqliteValueEncoding.ToUtcTicks(occurrence.ScheduledAt));
                command.Parameters.AddWithValue("@recordedAt", SqliteValueEncoding.ToUtcTicks(occurrence.RecordedAt));

                return await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        return recorded is string;
    }

    /// <inheritdoc />
    public async ValueTask<RecurringOccurrence?> GetLastAsync(string loopName, string? tenantId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loopName);

        // SQLite's IS operator performs null-safe equality matching so a null tenant matches only unscoped rows.
        var sql = $"""
                   SELECT occurrence_key, loop_name, tenant_id, scheduled_at, recorded_at
                   FROM {_tableName}
                   WHERE loop_name = @loopName AND tenant_id IS @tenantId
                   ORDER BY scheduled_at DESC, recorded_at DESC
                   LIMIT 1;
                   """;

        return await SqliteRetryExecutor.ExecuteAsync(
            async ct =>
            {
                var lease = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
                await using (lease.ConfigureAwait(false))
                {
                    using var command = lease.Connection.CreateCommand();
                    command.CommandText = sql;
                    command.Parameters.AddWithValue("@loopName", loopName);
                    command.Parameters.AddWithValue("@tenantId", (object?) tenantId ?? DBNull.Value);

                    using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);

                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return null;
                    }

                    return new RecurringOccurrence(
                        reader.GetString(1),
                        reader.IsDBNull(2) ? null : reader.GetString(2),
                        reader.GetString(0),
                        SqliteValueEncoding.FromUtcTicks(reader.GetInt64(3)),
                        SqliteValueEncoding.FromUtcTicks(reader.GetInt64(4)));
                }
            },
            _connectionFactory.PragmaOptions,
            cancellationToken).ConfigureAwait(false);
    }
}
