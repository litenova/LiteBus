using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     SQLite-backed saga store with optimistic concurrency on <c>optimistic_lock_version</c>.
/// </summary>
public sealed class SqliteSagaStore : ISagaStore
{
    /// <summary>
    ///     The time provider used to stamp create and update timestamps.
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    ///     The SQLite connection factory used to open leases and execute serialized writes.
    /// </summary>
    private readonly SqliteConnectionFactory _connectionFactory;

    /// <summary>
    ///     The serializer used to convert saga state objects to JSON.
    /// </summary>
    private readonly IMessageSerializer _serializer;

    /// <summary>
    ///     The quoted saga table name built from store options at construction time.
    /// </summary>
    private readonly string _tableName;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteSagaStore" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="serializer">The serializer used to convert saga state objects to JSON.</param>
    /// <param name="options">The saga store options.</param>
    /// <param name="clock">The time provider used to stamp create and update timestamps.</param>
    public SqliteSagaStore(
        SqliteConnectionFactory connectionFactory,
        IMessageSerializer serializer,
        SqliteSagaStoreOptions? options = null,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(serializer);

        options ??= new SqliteSagaStoreOptions();
        _connectionFactory = connectionFactory;
        _serializer = serializer;
        _clock = clock ?? TimeProvider.System;
        _tableName = SqliteIdentifier.Quote(options.TableName);
    }

    /// <inheritdoc />
    public async Task<SagaInstance<TState>?> LoadAsync<TState>(
        SagaCorrelation correlation,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(correlation);

        var row = await SqliteRetryExecutor.ExecuteAsync<SagaRowSnapshot?>(
            async ct =>
            {
                var lease = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
                await using (lease.ConfigureAwait(false))
                {
                    return await LoadCoreAsync(lease.Connection, null, _tableName, correlation, ct).ConfigureAwait(false);
                }
            },
            _connectionFactory.PragmaOptions,
            cancellationToken).ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        return await MapInstanceAsync<TState>(_serializer, row, correlation, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Loads one saga row snapshot on a caller-owned connection.
    /// </summary>
    /// <param name="connection">The open SQLite connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="tableName">The quoted saga table name.</param>
    /// <param name="correlation">The correlation that identifies the saga instance.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The row snapshot, or <see langword="null" /> when no row exists.</returns>
    internal static async Task<SagaRowSnapshot?> LoadCoreAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string tableName,
        SagaCorrelation correlation,
        CancellationToken cancellationToken)
    {
        var sql = $"""
                   SELECT state_json, optimistic_lock_version, status, status_reason, last_applied_message_id
                   FROM {tableName}
                   WHERE correlation_id = @correlation_id
                       AND saga_type = @saga_type
                       AND tenant_id = @tenant_id
                   LIMIT 1;
                   """;

        using var command = CreateCommand(connection, transaction, sql);
        AddCorrelationKeyParameters(command, correlation);

        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new SagaRowSnapshot(
            reader.GetString(0),
            reader.GetInt32(1),
            (SagaStatus) reader.GetInt32(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : SqliteValueEncoding.ParseGuid(reader.GetString(4)));
    }

    /// <summary>
    ///     Maps one saga row snapshot to a loaded saga instance.
    /// </summary>
    /// <typeparam name="TState">The saga state type.</typeparam>
    /// <param name="serializer">The serializer used to convert the snapshot payload to saga state.</param>
    /// <param name="snapshot">The row snapshot read from storage.</param>
    /// <param name="correlation">The correlation that identifies the saga instance.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The loaded saga instance.</returns>
    internal static async Task<SagaInstance<TState>?> MapInstanceAsync<TState>(
        IMessageSerializer serializer,
        SagaRowSnapshot snapshot,
        SagaCorrelation correlation,
        CancellationToken cancellationToken)
        where TState : class, new()
    {
        var state = await serializer.DeserializeAsync(typeof(TState), snapshot.StateJson, cancellationToken)
            .ConfigureAwait(false);

        if (state is not TState typedState)
        {
            throw new MessageSerializationException(
                typeof(TState),
                "deserialized",
                new InvalidCastException(
                    $"Saga state payload deserialized to '{state?.GetType().FullName ?? "null"}' but '{typeof(TState).FullName}' was requested."));
        }

        return new SagaInstance<TState>
        {
            Correlation = correlation,
            State = typedState,
            Version = snapshot.Version,
            Status = snapshot.Status,
            StatusReason = snapshot.StatusReason,
            LastAppliedMessageId = snapshot.LastAppliedMessageId
        };
    }

    /// <inheritdoc />
    public async Task SaveAsync<TState>(
        SagaSaveItem<TState> item,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(item.Correlation);
        ArgumentNullException.ThrowIfNull(item.State);
        ArgumentOutOfRangeException.ThrowIfNegative(item.ExpectedVersion);

        var now = _clock.GetUtcNow();
        var stateJson = await _serializer.SerializeAsync(item.State, cancellationToken).ConfigureAwait(false);

        await _connectionFactory.ExecuteWriteAsync(
            (connection, transaction, ct) => SaveCoreAsync(
                connection,
                transaction,
                _tableName,
                stateJson,
                now,
                item,
                cancellationToken: ct),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SaveAndCompleteAsync<TState>(
        SagaSaveItem<TState> item,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(item.Correlation);
        ArgumentNullException.ThrowIfNull(item.State);
        ArgumentOutOfRangeException.ThrowIfNegative(item.ExpectedVersion);

        var now = _clock.GetUtcNow();
        var stateJson = await _serializer.SerializeAsync(item.State, cancellationToken).ConfigureAwait(false);

        await _connectionFactory.ExecuteWriteAsync(
            (connection, transaction, ct) => SaveAndCompleteCoreAsync(
                connection,
                transaction,
                _tableName,
                stateJson,
                now,
                item,
                cancellationToken: ct),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Saves saga state using optimistic concurrency on a caller-owned connection.
    /// </summary>
    /// <typeparam name="TState">The saga state type.</typeparam>
    /// <param name="connection">The open SQLite connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="tableName">The quoted saga table name.</param>
    /// <param name="stateJson">The serialized state JSON.</param>
    /// <param name="now">The current timestamp.</param>
    /// <param name="item">The correlation, state snapshot, and expected version for the save.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the save succeeds.</returns>
    internal static async Task SaveCoreAsync<TState>(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string tableName,
        string stateJson,
        DateTimeOffset now,
        SagaSaveItem<TState> item,
        CancellationToken cancellationToken)
        where TState : class, new()
    {
        if (item.ExpectedVersion == 0)
        {
            var insertSql = $"""
                             INSERT INTO {tableName} (
                                 correlation_id,
                                 saga_type,
                                 tenant_id,
                                 state_json,
                                 optimistic_lock_version,
                                 status,
                                 status_reason,
                                 last_applied_message_id,
                                 created_at,
                                 updated_at)
                             VALUES (
                                 @correlation_id,
                                 @saga_type,
                                 @tenant_id,
                                 @state_json,
                                 1,
                                 @status,
                                 @status_reason,
                                 @applied_message_id,
                                 @now,
                                 @now)
                             ON CONFLICT (correlation_id, saga_type, tenant_id) DO NOTHING;
                             """;

            using var insertCommand = CreateCommand(connection, transaction, insertSql);
            AddCorrelationParameters(
                insertCommand,
                item.Correlation,
                stateJson,
                now,
                item.AppliedMessageId,
                (int) item.Status,
                item.StatusReason);
            var inserted = await insertCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            if (inserted == 0)
            {
                throw new SagaConcurrencyException(item.Correlation);
            }

            return;
        }

        var updateSql = $"""
                         UPDATE {tableName}
                         SET
                             state_json = @state_json,
                             optimistic_lock_version = optimistic_lock_version + 1,
                             status = @status,
                             status_reason = @status_reason,
                             last_applied_message_id = COALESCE(@applied_message_id, last_applied_message_id),
                             updated_at = @now
                         WHERE correlation_id = @correlation_id
                             AND saga_type = @saga_type
                             AND tenant_id = @tenant_id
                             AND optimistic_lock_version = @expected_version
                             AND status <> @completed_status AND status <> @faulted_status;
                         """;

        using var updateCommand = CreateCommand(connection, transaction, updateSql);
        AddCorrelationParameters(
            updateCommand,
            item.Correlation,
            stateJson,
            now,
            item.AppliedMessageId,
            (int) item.Status,
            item.StatusReason);
        updateCommand.Parameters.Add("@expected_version", SqliteType.Integer).Value = item.ExpectedVersion;
        updateCommand.Parameters.Add("@completed_status", SqliteType.Integer).Value = (int) SagaStatus.Completed;
        updateCommand.Parameters.Add("@faulted_status", SqliteType.Integer).Value = (int) SagaStatus.Faulted;

        var updated = await updateCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        if (updated == 0)
        {
            throw new SagaConcurrencyException(item.Correlation);
        }
    }

    /// <summary>
    ///     Writes the final saga state and marks the instance completed on a caller-owned connection.
    /// </summary>
    /// <typeparam name="TState">The saga state type.</typeparam>
    /// <param name="connection">The open SQLite connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="tableName">The quoted saga table name.</param>
    /// <param name="stateJson">The serialized final state JSON.</param>
    /// <param name="now">The current timestamp.</param>
    /// <param name="item">The correlation, final state snapshot, and expected version for the write.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the atomic save and completion succeeds.</returns>
    /// <remarks>
    ///     The write stores a null status reason: a completed saga has no hold reason.
    /// </remarks>
    internal static async Task SaveAndCompleteCoreAsync<TState>(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string tableName,
        string stateJson,
        DateTimeOffset now,
        SagaSaveItem<TState> item,
        CancellationToken cancellationToken)
        where TState : class, new()
    {
        if (item.ExpectedVersion == 0)
        {
            var insertSql = $"""
                             INSERT INTO {tableName} (
                                 correlation_id,
                                 saga_type,
                                 tenant_id,
                                 state_json,
                                 optimistic_lock_version,
                                 status,
                                 status_reason,
                                 last_applied_message_id,
                                 created_at,
                                 updated_at)
                             VALUES (
                                 @correlation_id,
                                 @saga_type,
                                 @tenant_id,
                                 @state_json,
                                 1,
                                 @status,
                                 @status_reason,
                                 @applied_message_id,
                                 @now,
                                 @now)
                             ON CONFLICT (correlation_id, saga_type, tenant_id) DO NOTHING;
                             """;

            using var insertCommand = CreateCommand(connection, transaction, insertSql);
            AddCorrelationParameters(
                insertCommand,
                item.Correlation,
                stateJson,
                now,
                item.AppliedMessageId,
                (int) SagaStatus.Completed,
                null);
            var inserted = await insertCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            if (inserted == 0)
            {
                throw new SagaConcurrencyException(item.Correlation);
            }

            return;
        }

        var updateSql = $"""
                         UPDATE {tableName}
                         SET
                             state_json = @state_json,
                             optimistic_lock_version = optimistic_lock_version + 1,
                             status = @status,
                             status_reason = @status_reason,
                             last_applied_message_id = COALESCE(@applied_message_id, last_applied_message_id),
                             updated_at = @now
                         WHERE correlation_id = @correlation_id
                             AND saga_type = @saga_type
                             AND tenant_id = @tenant_id
                             AND optimistic_lock_version = @expected_version
                             AND status <> @completed_status AND status <> @faulted_status;
                         """;

        using var updateCommand = CreateCommand(connection, transaction, updateSql);
        AddCorrelationParameters(
            updateCommand,
            item.Correlation,
            stateJson,
            now,
            item.AppliedMessageId,
            (int) SagaStatus.Completed,
            null);
        updateCommand.Parameters.Add("@expected_version", SqliteType.Integer).Value = item.ExpectedVersion;
        updateCommand.Parameters.Add("@completed_status", SqliteType.Integer).Value = (int) SagaStatus.Completed;
        updateCommand.Parameters.Add("@faulted_status", SqliteType.Integer).Value = (int) SagaStatus.Faulted;

        var updated = await updateCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        if (updated == 0)
        {
            throw new SagaConcurrencyException(item.Correlation);
        }
    }

    /// <inheritdoc />
    public async Task CompleteAsync(SagaCompleteItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(item.Correlation);
        ArgumentOutOfRangeException.ThrowIfNegative(item.ExpectedVersion);

        var now = _clock.GetUtcNow();

        await _connectionFactory.ExecuteWriteAsync(
            (connection, transaction, ct) => CompleteCoreAsync(
                connection,
                transaction,
                _tableName,
                now,
                item,
                cancellationToken: ct),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Marks a saga instance completed on a caller-owned connection.
    /// </summary>
    /// <param name="connection">The open SQLite connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="tableName">The quoted saga table name.</param>
    /// <param name="now">The current timestamp.</param>
    /// <param name="item">The correlation and expected version for completion.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when completion is recorded.</returns>
    /// <remarks>
    ///     Completion clears the stored status reason: a completed saga has no hold reason.
    /// </remarks>
    internal static async Task CompleteCoreAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string tableName,
        DateTimeOffset now,
        SagaCompleteItem item,
        CancellationToken cancellationToken)
    {
        var sql = $"""
                   UPDATE {tableName}
                   SET
                       status = @status,
                       status_reason = NULL,
                       optimistic_lock_version = optimistic_lock_version + 1,
                       last_applied_message_id = @applied_message_id,
                       updated_at = @now
                   WHERE correlation_id = @correlation_id
                       AND saga_type = @saga_type
                       AND tenant_id = @tenant_id
                       AND optimistic_lock_version = @expected_version
                       AND status <> @completed_status AND status <> @faulted_status;
                   """;

        using var command = CreateCommand(connection, transaction, sql);
        AddCorrelationKeyParameters(command, item.Correlation);
        command.Parameters.Add("@status", SqliteType.Integer).Value = (int) SagaStatus.Completed;
        command.Parameters.Add("@completed_status", SqliteType.Integer).Value = (int) SagaStatus.Completed;
        command.Parameters.Add("@faulted_status", SqliteType.Integer).Value = (int) SagaStatus.Faulted;
        command.Parameters.Add("@expected_version", SqliteType.Integer).Value = item.ExpectedVersion;
        AddOptionalParameter(
            command,
            "@applied_message_id",
            SqliteType.Text,
            SqliteValueEncoding.FormatNullableGuid(item.AppliedMessageId));
        command.Parameters.Add("@now", SqliteType.Integer).Value = SqliteValueEncoding.ToUtcTicks(now);

        var updated = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        if (updated == 0)
        {
            throw new SagaConcurrencyException(item.Correlation);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SagaInstanceSummary>> QueryAsync(
        SagaQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(filter.Take, 0);

        return await SqliteRetryExecutor.ExecuteAsync<IReadOnlyList<SagaInstanceSummary>>(
            async ct =>
            {
                var lease = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
                await using (lease.ConfigureAwait(false))
                {
                    return await QueryCoreAsync(lease.Connection, null, _tableName, filter, ct).ConfigureAwait(false);
                }
            },
            _connectionFactory.PragmaOptions,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Queries persisted saga rows that match the supplied filter on a caller-owned connection.
    /// </summary>
    /// <param name="connection">The open SQLite connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="tableName">The quoted saga table name.</param>
    /// <param name="filter">The optional query predicates.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The matching saga summaries.</returns>
    internal static async Task<IReadOnlyList<SagaInstanceSummary>> QueryCoreAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string tableName,
        SagaQueryFilter filter,
        CancellationToken cancellationToken)
    {
        var sql = $"""
                   SELECT correlation_id, saga_type, tenant_id, optimistic_lock_version, status, status_reason, created_at, updated_at
                   FROM {tableName}
                   WHERE (@saga_type IS NULL OR saga_type = @saga_type)
                       AND (@correlation_id IS NULL OR correlation_id = @correlation_id)
                       AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                       AND (@is_completed IS NULL OR ((@is_completed = 1 AND status = @completed_status) OR (@is_completed = 0 AND status <> @completed_status)))
                       AND (@status IS NULL OR status = @status)
                   ORDER BY updated_at {(filter.SortOrder == SagaQuerySortOrder.OldestFirst ? "ASC" : "DESC")}
                   LIMIT @take;
                   """;

        using var command = CreateCommand(connection, transaction, sql);
        AddOptionalParameter(command, "@saga_type", SqliteType.Text, filter.SagaDefinitionId);
        AddOptionalParameter(command, "@correlation_id", SqliteType.Text, filter.CorrelationId);
        AddOptionalParameter(command, "@tenant_id", SqliteType.Text, NormalizeTenantFilter(filter.TenantId));
        AddOptionalParameter(
            command,
            "@is_completed",
            SqliteType.Integer,
            filter.IsCompleted.HasValue ? (filter.IsCompleted.Value ? 1 : 0) : null);
        command.Parameters.Add("@completed_status", SqliteType.Integer).Value = (int) SagaStatus.Completed;
        AddOptionalParameter(
            command,
            "@status",
            SqliteType.Integer,
            filter.Status.HasValue ? (int) filter.Status.Value : null);
        command.Parameters.Add("@take", SqliteType.Integer).Value = filter.Take;

        List<SagaInstanceSummary> results = [];
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var tenantId = reader.GetString(2);
            var status = (SagaStatus) reader.GetInt32(4);

            results.Add(new SagaInstanceSummary
            {
                Correlation = new SagaCorrelation
                {
                    CorrelationId = reader.GetString(0),
                    SagaDefinitionId = reader.GetString(1),
                    TenantId = string.IsNullOrEmpty(tenantId) ? null : tenantId
                },
                Version = reader.GetInt32(3),
                IsCompleted = status == SagaStatus.Completed,
                Status = status,
                StatusReason = reader.IsDBNull(5) ? null : reader.GetString(5),
                CreatedAt = SqliteValueEncoding.FromUtcTicks(reader.GetInt64(6)),
                UpdatedAt = SqliteValueEncoding.FromUtcTicks(reader.GetInt64(7))
            });
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<int> PurgeAsync(SagaPurgeFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ValidatePurgeFilter(filter);

        return await _connectionFactory.ExecuteWriteAsync(
            (connection, transaction, ct) => PurgeCoreAsync(
                connection,
                transaction,
                _tableName,
                filter,
                cancellationToken: ct),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Purges persisted saga rows that match the supplied filter on a caller-owned connection.
    /// </summary>
    /// <param name="connection">The open SQLite connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="tableName">The quoted saga table name.</param>
    /// <param name="filter">The optional purge predicates.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The number of rows removed.</returns>
    internal static async Task<int> PurgeCoreAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string tableName,
        SagaPurgeFilter filter,
        CancellationToken cancellationToken)
    {
        var sql = filter.Take is null
            ? $"""
               DELETE FROM {tableName}
               WHERE (@saga_type IS NULL OR saga_type = @saga_type)
                   AND (@correlation_id IS NULL OR correlation_id = @correlation_id)
                   AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                   AND (@is_completed IS NULL OR ((@is_completed = 1 AND status = @completed_status) OR (@is_completed = 0 AND status <> @completed_status)))
                   AND (@completed_before IS NULL OR (status = @completed_status AND updated_at < @completed_before));
               """
            : $"""
               DELETE FROM {tableName}
               WHERE rowid IN (
                   SELECT rowid
                   FROM {tableName}
                   WHERE (@saga_type IS NULL OR saga_type = @saga_type)
                       AND (@correlation_id IS NULL OR correlation_id = @correlation_id)
                       AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                       AND (@is_completed IS NULL OR ((@is_completed = 1 AND status = @completed_status) OR (@is_completed = 0 AND status <> @completed_status)))
                       AND (@completed_before IS NULL OR (status = @completed_status AND updated_at < @completed_before))
                   ORDER BY updated_at ASC
                   LIMIT @batchSize
               );
               """;

        using var command = CreateCommand(connection, transaction, sql);
        AddOptionalParameter(command, "@saga_type", SqliteType.Text, filter.SagaDefinitionId);
        AddOptionalParameter(command, "@correlation_id", SqliteType.Text, filter.CorrelationId);
        AddOptionalParameter(command, "@tenant_id", SqliteType.Text, NormalizeTenantFilter(filter.TenantId));
        AddOptionalParameter(
            command,
            "@is_completed",
            SqliteType.Integer,
            filter.IsCompleted.HasValue ? (filter.IsCompleted.Value ? 1 : 0) : null);
        command.Parameters.Add("@completed_status", SqliteType.Integer).Value = (int) SagaStatus.Completed;
        AddOptionalParameter(
            command,
            "@completed_before",
            SqliteType.Integer,
            SqliteValueEncoding.ToNullableUtcTicks(filter.CompletedBefore));

        if (filter.Take is not null)
        {
            command.Parameters.Add("@batchSize", SqliteType.Integer).Value = filter.Take.Value;
        }

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Validates that a purge filter scopes deletions to a predicate or a batch limit.
    /// </summary>
    /// <param name="filter">The purge filter to validate.</param>
    /// <exception cref="ArgumentException">
    ///     Thrown when the filter has no predicates and no <see cref="SagaPurgeFilter.Take" /> limit.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Thrown when <see cref="SagaPurgeFilter.Take" /> is zero or negative.
    /// </exception>
    internal static void ValidatePurgeFilter(SagaPurgeFilter filter)
    {
        if (filter.Take is not null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(filter.Take.Value, 0);
        }

        if (filter is
            {
                SagaDefinitionId: null,
                CorrelationId: null,
                TenantId: null,
                IsCompleted: null,
                CompletedBefore: null,
                Take: null
            })
        {
            throw new ArgumentException(
                "Saga purge requires at least one predicate or a Take limit; refusing to delete every saga row.",
                nameof(filter));
        }
    }

    /// <summary>
    ///     Creates a command bound to a caller-owned connection and optional transaction.
    /// </summary>
    /// <param name="connection">The open SQLite connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="sql">The SQL text.</param>
    /// <returns>The initialized command.</returns>
    private static SqliteCommand CreateCommand(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    /// <summary>
    ///     Adds correlation key parameters to one command.
    /// </summary>
    /// <param name="command">The command receiving parameters.</param>
    /// <param name="correlation">The saga correlation.</param>
    private static void AddCorrelationKeyParameters(SqliteCommand command, SagaCorrelation correlation)
    {
        command.Parameters.Add("@correlation_id", SqliteType.Text).Value = correlation.CorrelationId;
        command.Parameters.Add("@saga_type", SqliteType.Text).Value = correlation.SagaDefinitionId;
        command.Parameters.Add("@tenant_id", SqliteType.Text).Value = DurableTenantId.Normalize(correlation.TenantId);
    }

    /// <summary>
    ///     Adds correlation, state, lifecycle state, and timestamp parameters to one command.
    /// </summary>
    /// <param name="command">The command receiving parameters.</param>
    /// <param name="correlation">The saga correlation.</param>
    /// <param name="stateJson">The serialized state JSON.</param>
    /// <param name="now">The current timestamp.</param>
    /// <param name="appliedMessageId">The durable inbox message identifier applied by this save.</param>
    /// <param name="status">The lifecycle state value persisted with the saga row.</param>
    /// <param name="statusReason">The status reason persisted with the saga row.</param>
    private static void AddCorrelationParameters(
        SqliteCommand command,
        SagaCorrelation correlation,
        string stateJson,
        DateTimeOffset now,
        Guid? appliedMessageId,
        int status,
        string? statusReason)
    {
        AddCorrelationKeyParameters(command, correlation);

        command.Parameters.Add("@state_json", SqliteType.Text).Value = stateJson;
        command.Parameters.Add("@status", SqliteType.Integer).Value = status;
        AddOptionalParameter(command, "@status_reason", SqliteType.Text, statusReason);
        AddOptionalParameter(
            command,
            "@applied_message_id",
            SqliteType.Text,
            SqliteValueEncoding.FormatNullableGuid(appliedMessageId));
        command.Parameters.Add("@now", SqliteType.Integer).Value = SqliteValueEncoding.ToUtcTicks(now);
    }

    /// <summary>
    ///     Adds a nullable parameter with an explicit SQLite type.
    /// </summary>
    /// <param name="command">The command receiving the parameter.</param>
    /// <param name="name">The parameter name including the SQL prefix.</param>
    /// <param name="type">The SQLite parameter type.</param>
    /// <param name="value">The parameter value, or <see langword="null" /> to bind a database null.</param>
    private static void AddOptionalParameter(
        SqliteCommand command,
        string name,
        SqliteType type,
        object? value)
    {
        var parameter = command.Parameters.Add(name, type);
        parameter.Value = value ?? DBNull.Value;
    }

    /// <summary>
    ///     Preserves an omitted tenant filter while normalizing an explicit unscoped tenant.
    /// </summary>
    /// <param name="tenantId">The optional tenant filter.</param>
    /// <returns>
    ///     <see langword="null" /> when the query should include all tenants; otherwise, the normalized tenant identifier.
    /// </returns>
    private static string? NormalizeTenantFilter(string? tenantId)
    {
        return tenantId is null ? null : DurableTenantId.Normalize(tenantId);
    }
}
