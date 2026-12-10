using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.PostgreSql;
using Npgsql;
using NpgsqlTypes;

namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     PostgreSQL-backed saga store with optimistic concurrency on <c>optimistic_lock_version</c>.
/// </summary>
public sealed class PostgreSqlSagaStore : ISagaStore
{
    /// <summary>
    ///     The time provider used to stamp create and update timestamps.
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    ///     The PostgreSQL data source used to open commands against the saga table.
    /// </summary>
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>
    ///     The serializer used to convert saga state objects to JSON.
    /// </summary>
    private readonly IMessageSerializer _serializer;

    /// <summary>
    ///     The quoted qualified saga table name built from store options at construction time.
    /// </summary>
    private readonly string _tableName;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlSagaStore" /> class.
    /// </summary>
    /// <param name="dataSource">The PostgreSQL data source.</param>
    /// <param name="serializer">The serializer used to convert saga state objects to JSON.</param>
    /// <param name="options">The saga store options.</param>
    /// <param name="clock">The time provider used to stamp create and update timestamps.</param>
    public PostgreSqlSagaStore(
        NpgsqlDataSource dataSource,
        IMessageSerializer serializer,
        PostgreSqlSagaStoreOptions? options = null,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(serializer);

        options ??= new PostgreSqlSagaStoreOptions();
        _dataSource = dataSource;
        _serializer = serializer;
        _clock = clock ?? TimeProvider.System;
        _tableName = PostgreSqlIdentifier.Qualify(options.SchemaName, options.TableName);
    }

    /// <inheritdoc />
    public async Task<SagaInstance<TState>?> LoadAsync<TState>(
        SagaCorrelation correlation,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(correlation);

        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var snapshot = await LoadCoreAsync(connection, null, _tableName, correlation, cancellationToken)
            .ConfigureAwait(false);

        if (snapshot is null)
        {
            return null;
        }

        var state = await _serializer.DeserializeAsync(typeof(TState), snapshot.StateJson, cancellationToken).ConfigureAwait(false);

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

    /// <summary>
    ///     Loads one saga row snapshot on a caller-owned connection.
    /// </summary>
    /// <param name="connection">The open PostgreSQL connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing PostgreSQL transaction.</param>
    /// <param name="tableName">The quoted qualified saga table name.</param>
    /// <param name="correlation">The correlation that identifies the saga instance.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The row snapshot, or <see langword="null" /> when no row exists.</returns>
    internal static async Task<SagaRowSnapshot?> LoadCoreAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string tableName,
        SagaCorrelation correlation,
        CancellationToken cancellationToken)
    {
        var sql = $"""
                   SELECT state_json::text, optimistic_lock_version, status, status_reason, last_applied_message_id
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
            reader.IsDBNull(4) ? null : reader.GetGuid(4));
    }

    /// <inheritdoc />
    public async Task SaveAsync<TState>(
        SagaSaveItem<TState> item,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(item.State);
        ArgumentOutOfRangeException.ThrowIfNegative(item.ExpectedVersion);

        var now = _clock.GetUtcNow();
        var stateJson = await _serializer.SerializeAsync(item.State, cancellationToken).ConfigureAwait(false);

        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await SaveCoreAsync(connection, null, _tableName, stateJson, now, item, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SaveAndCompleteAsync<TState>(
        SagaSaveItem<TState> item,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(item.State);
        ArgumentOutOfRangeException.ThrowIfNegative(item.ExpectedVersion);

        var now = _clock.GetUtcNow();
        var stateJson = await _serializer.SerializeAsync(item.State, cancellationToken).ConfigureAwait(false);

        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await SaveAndCompleteCoreAsync(connection, null, _tableName, stateJson, now, item, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Saves saga state using optimistic concurrency on a caller-owned connection.
    /// </summary>
    /// <typeparam name="TState">The saga state type.</typeparam>
    /// <param name="connection">The open PostgreSQL connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing PostgreSQL transaction.</param>
    /// <param name="tableName">The quoted qualified saga table name.</param>
    /// <param name="stateJson">The serialized state JSON.</param>
    /// <param name="now">The current timestamp.</param>
    /// <param name="item">The correlation, state snapshot, and expected version for the save.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the save succeeds.</returns>
    internal static async Task SaveCoreAsync<TState>(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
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
        updateCommand.Parameters.AddWithValue("expected_version", item.ExpectedVersion);
        updateCommand.Parameters.AddWithValue("completed_status", NpgsqlDbType.Integer, (int) SagaStatus.Completed);
        updateCommand.Parameters.AddWithValue("faulted_status", NpgsqlDbType.Integer, (int) SagaStatus.Faulted);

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
    /// <param name="connection">The open PostgreSQL connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing PostgreSQL transaction.</param>
    /// <param name="tableName">The quoted qualified saga table name.</param>
    /// <param name="stateJson">The serialized final state JSON.</param>
    /// <param name="now">The current timestamp.</param>
    /// <param name="item">The correlation, final state snapshot, and expected version for the write.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the atomic save and completion succeeds.</returns>
    /// <remarks>
    ///     The write stores a null status reason: a completed saga has no hold reason.
    /// </remarks>
    internal static async Task SaveAndCompleteCoreAsync<TState>(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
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
        updateCommand.Parameters.AddWithValue("expected_version", item.ExpectedVersion);
        updateCommand.Parameters.AddWithValue("completed_status", NpgsqlDbType.Integer, (int) SagaStatus.Completed);
        updateCommand.Parameters.AddWithValue("faulted_status", NpgsqlDbType.Integer, (int) SagaStatus.Faulted);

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
        ArgumentOutOfRangeException.ThrowIfNegative(item.ExpectedVersion);

        var now = _clock.GetUtcNow();

        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await CompleteCoreAsync(connection, null, _tableName, now, item, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Marks a saga instance completed on a caller-owned connection.
    /// </summary>
    /// <param name="connection">The open PostgreSQL connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing PostgreSQL transaction.</param>
    /// <param name="tableName">The quoted qualified saga table name.</param>
    /// <param name="now">The current timestamp.</param>
    /// <param name="item">The correlation and expected version for completion.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when completion is recorded.</returns>
    /// <remarks>
    ///     Completion clears the stored status reason: a completed saga has no hold reason.
    /// </remarks>
    internal static async Task CompleteCoreAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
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
        command.Parameters.AddWithValue("status", NpgsqlDbType.Integer, (int) SagaStatus.Completed);
        command.Parameters.AddWithValue("completed_status", NpgsqlDbType.Integer, (int) SagaStatus.Completed);
        command.Parameters.AddWithValue("faulted_status", NpgsqlDbType.Integer, (int) SagaStatus.Faulted);
        command.Parameters.AddWithValue("expected_version", item.ExpectedVersion);
        AddOptionalParameter(command, "applied_message_id", NpgsqlDbType.Uuid, item.AppliedMessageId);
        command.Parameters.AddWithValue("now", now);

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

        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await QueryCoreAsync(connection, null, _tableName, filter, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Queries persisted saga rows that match the supplied filter on a caller-owned connection.
    /// </summary>
    /// <param name="connection">The open PostgreSQL connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing PostgreSQL transaction.</param>
    /// <param name="tableName">The quoted qualified saga table name.</param>
    /// <param name="filter">The optional query predicates.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The matching saga summaries.</returns>
    internal static async Task<IReadOnlyList<SagaInstanceSummary>> QueryCoreAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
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
                       AND (@is_completed IS NULL OR ((@is_completed = true AND status = @completed_status) OR (@is_completed = false AND status <> @completed_status)))
                       AND (@status IS NULL OR status = @status)
                   ORDER BY updated_at {(filter.SortOrder == SagaQuerySortOrder.OldestFirst ? "ASC" : "DESC")}
                   LIMIT @take;
                   """;

        using var command = CreateCommand(connection, transaction, sql);
        AddOptionalParameter(command, "saga_type", NpgsqlDbType.Text, filter.SagaDefinitionId);
        AddOptionalParameter(command, "correlation_id", NpgsqlDbType.Text, filter.CorrelationId);
        AddOptionalParameter(command, "tenant_id", NpgsqlDbType.Text, NormalizeTenantFilter(filter.TenantId));
        AddOptionalParameter(command, "is_completed", NpgsqlDbType.Boolean, filter.IsCompleted);
        command.Parameters.AddWithValue("completed_status", NpgsqlDbType.Integer, (int) SagaStatus.Completed);
        AddOptionalParameter(
            command,
            "status",
            NpgsqlDbType.Integer,
            filter.Status.HasValue ? (int) filter.Status.Value : null);
        command.Parameters.AddWithValue("take", NpgsqlDbType.Integer, filter.Take);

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
                Status = status,
                StatusReason = reader.IsDBNull(5) ? null : reader.GetString(5),
                IsCompleted = status == SagaStatus.Completed,
                CreatedAt = reader.GetFieldValue<DateTimeOffset>(6),
                UpdatedAt = reader.GetFieldValue<DateTimeOffset>(7)
            });
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<int> PurgeAsync(SagaPurgeFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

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

        using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await PurgeCoreAsync(connection, null, _tableName, filter, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Purges persisted saga rows that match the supplied filter on a caller-owned connection.
    /// </summary>
    /// <param name="connection">The open PostgreSQL connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing PostgreSQL transaction.</param>
    /// <param name="tableName">The quoted qualified saga table name.</param>
    /// <param name="filter">The optional purge predicates.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The number of rows removed.</returns>
    internal static async Task<int> PurgeCoreAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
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
                   AND (@is_completed IS NULL OR ((@is_completed = true AND status = @completed_status) OR (@is_completed = false AND status <> @completed_status)))
                   AND (@completed_before IS NULL OR (status = @completed_status AND updated_at < @completed_before));
               """
            : $"""
               DELETE FROM {tableName}
               WHERE ctid IN (
                   SELECT ctid
                   FROM {tableName}
                   WHERE (@saga_type IS NULL OR saga_type = @saga_type)
                       AND (@correlation_id IS NULL OR correlation_id = @correlation_id)
                       AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                       AND (@is_completed IS NULL OR ((@is_completed = true AND status = @completed_status) OR (@is_completed = false AND status <> @completed_status)))
                       AND (@completed_before IS NULL OR (status = @completed_status AND updated_at < @completed_before))
                   ORDER BY updated_at ASC
                   LIMIT @take
               );
               """;

        using var command = CreateCommand(connection, transaction, sql);
        AddOptionalParameter(command, "saga_type", NpgsqlDbType.Text, filter.SagaDefinitionId);
        AddOptionalParameter(command, "correlation_id", NpgsqlDbType.Text, filter.CorrelationId);
        AddOptionalParameter(command, "tenant_id", NpgsqlDbType.Text, NormalizeTenantFilter(filter.TenantId));
        AddOptionalParameter(command, "is_completed", NpgsqlDbType.Boolean, filter.IsCompleted);
        command.Parameters.AddWithValue("completed_status", NpgsqlDbType.Integer, (int) SagaStatus.Completed);
        AddOptionalParameter(command, "completed_before", NpgsqlDbType.TimestampTz, filter.CompletedBefore);

        if (filter.Take is not null)
        {
            command.Parameters.AddWithValue("take", NpgsqlDbType.Integer, filter.Take.Value);
        }

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Opens one PostgreSQL connection for a single store operation.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The open connection disposed by the caller.</returns>
    private async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        return await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates a command bound to a caller-owned connection and optional transaction.
    /// </summary>
    /// <param name="connection">The open connection that owns the command lifetime.</param>
    /// <param name="transaction">The optional enclosing PostgreSQL transaction.</param>
    /// <param name="sql">The SQL text.</param>
    /// <returns>The initialized command.</returns>
    private static NpgsqlCommand CreateCommand(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql)
    {
        var command = new NpgsqlCommand(sql, connection);
        command.Transaction = transaction;
        return command;
    }

    /// <summary>
    ///     Adds correlation key parameters to one command.
    /// </summary>
    /// <param name="command">The command receiving parameters.</param>
    /// <param name="correlation">The saga correlation.</param>
    private static void AddCorrelationKeyParameters(NpgsqlCommand command, SagaCorrelation correlation)
    {
        command.Parameters.AddWithValue("correlation_id", correlation.CorrelationId);
        command.Parameters.AddWithValue("saga_type", correlation.SagaDefinitionId);
        command.Parameters.AddWithValue("tenant_id", NormalizeTenantId(correlation.TenantId));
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
        NpgsqlCommand command,
        SagaCorrelation correlation,
        string stateJson,
        DateTimeOffset now,
        Guid? appliedMessageId,
        int status,
        string? statusReason)
    {
        AddCorrelationKeyParameters(command, correlation);

        var stateParameter = command.Parameters.Add("state_json", NpgsqlDbType.Jsonb);
        stateParameter.Value = stateJson;
        command.Parameters.AddWithValue("status", NpgsqlDbType.Integer, status);
        AddOptionalParameter(command, "status_reason", NpgsqlDbType.Text, statusReason);
        AddOptionalParameter(command, "applied_message_id", NpgsqlDbType.Uuid, appliedMessageId);
        command.Parameters.AddWithValue("now", now);
    }

    /// <summary>
    ///     Adds a nullable parameter with an explicit PostgreSQL type.
    /// </summary>
    /// <param name="command">The command receiving the parameter.</param>
    /// <param name="name">The parameter name without the SQL prefix.</param>
    /// <param name="type">The PostgreSQL parameter type.</param>
    /// <param name="value">The parameter value, or <see langword="null" /> to bind a database null.</param>
    private static void AddOptionalParameter(
        NpgsqlCommand command,
        string name,
        NpgsqlDbType type,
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
        return tenantId is null ? null : NormalizeTenantId(tenantId);
    }

    /// <summary>
    ///     Normalizes tenant identifiers for primary-key storage.
    /// </summary>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <returns>The normalized tenant identifier stored in saga rows.</returns>
    private static string NormalizeTenantId(string? tenantId)
    {
        return string.IsNullOrWhiteSpace(tenantId) ? string.Empty : tenantId;
    }
}
