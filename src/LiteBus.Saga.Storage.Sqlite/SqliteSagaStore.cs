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

        var sql = $"""
                   SELECT state_json, optimistic_lock_version, is_completed, last_applied_message_id
                   FROM {_tableName}
                   WHERE correlation_id = @correlation_id
                       AND saga_type = @saga_type
                       AND tenant_id = @tenant_id
                   LIMIT 1;
                   """;

        var row = await SqliteRetryExecutor.ExecuteAsync<(string StateJson, int Version, bool IsCompleted, Guid? LastAppliedMessageId)?>(
            async ct =>
            {
                var lease = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
                await using (lease.ConfigureAwait(false))
                {
                    using var command = CreateCommand(lease.Connection, null, sql);
                    AddCorrelationKeyParameters(command, correlation);

                    using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);

                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return null;
                    }

                    var stateJson = reader.GetString(0);
                    var version = reader.GetInt32(1);
                    var isCompleted = reader.GetInt64(2) != 0;
                    Guid? lastAppliedMessageId = reader.IsDBNull(3)
                        ? null
                        : SqliteValueEncoding.ParseGuid(reader.GetString(3));

                    return (stateJson, version, isCompleted, lastAppliedMessageId);
                }
            },
            _connectionFactory.PragmaOptions,
            cancellationToken).ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        var loaded = row.Value;
        var state = await _serializer.DeserializeAsync(typeof(TState), loaded.StateJson, cancellationToken)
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
            Version = loaded.Version,
            IsCompleted = loaded.IsCompleted,
            LastAppliedMessageId = loaded.LastAppliedMessageId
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
            async (connection, transaction, ct) =>
            {
                if (item.ExpectedVersion == 0)
                {
                    var insertSql = $"""
                                     INSERT INTO {_tableName} (
                                         correlation_id,
                                         saga_type,
                                         tenant_id,
                                         state_json,
                                         optimistic_lock_version,
                                         is_completed,
                                         last_applied_message_id,
                                         created_at,
                                         updated_at)
                                     VALUES (
                                         @correlation_id,
                                         @saga_type,
                                         @tenant_id,
                                         @state_json,
                                         1,
                                         0,
                                         @applied_message_id,
                                         @now,
                                         @now)
                                     ON CONFLICT (correlation_id, saga_type, tenant_id) DO NOTHING;
                                     """;

                    using var insertCommand = CreateCommand(connection, transaction, insertSql);
                    AddCorrelationParameters(insertCommand, item.Correlation, stateJson, now, item.AppliedMessageId);
                    var inserted = await insertCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

                    if (inserted == 0)
                    {
                        throw new SagaConcurrencyException(item.Correlation);
                    }

                    return;
                }

                var updateSql = $"""
                                 UPDATE {_tableName}
                                 SET
                                     state_json = @state_json,
                                     optimistic_lock_version = optimistic_lock_version + 1,
                                     last_applied_message_id = COALESCE(@applied_message_id, last_applied_message_id),
                                     updated_at = @now
                                 WHERE correlation_id = @correlation_id
                                     AND saga_type = @saga_type
                                     AND tenant_id = @tenant_id
                                     AND optimistic_lock_version = @expected_version
                                     AND is_completed = 0;
                                 """;

                using var updateCommand = CreateCommand(connection, transaction, updateSql);
                AddCorrelationParameters(updateCommand, item.Correlation, stateJson, now, item.AppliedMessageId);
                updateCommand.Parameters.Add("@expected_version", SqliteType.Integer).Value = item.ExpectedVersion;

                var updated = await updateCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

                if (updated == 0)
                {
                    throw new SagaConcurrencyException(item.Correlation);
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task CompleteAsync(SagaCompleteItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(item.Correlation);
        ArgumentOutOfRangeException.ThrowIfNegative(item.ExpectedVersion);

        var now = _clock.GetUtcNow();

        var sql = $"""
                   UPDATE {_tableName}
                   SET
                       is_completed = 1,
                       optimistic_lock_version = optimistic_lock_version + 1,
                       last_applied_message_id = @applied_message_id,
                       updated_at = @now
                   WHERE correlation_id = @correlation_id
                       AND saga_type = @saga_type
                       AND tenant_id = @tenant_id
                       AND optimistic_lock_version = @expected_version
                       AND is_completed = 0;
                   """;

        await _connectionFactory.ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                using var command = CreateCommand(connection, transaction, sql);
                AddCorrelationKeyParameters(command, item.Correlation);
                command.Parameters.Add("@expected_version", SqliteType.Integer).Value = item.ExpectedVersion;
                AddOptionalParameter(
                    command,
                    "@applied_message_id",
                    SqliteType.Text,
                    SqliteValueEncoding.FormatNullableGuid(item.AppliedMessageId));
                command.Parameters.Add("@now", SqliteType.Integer).Value = SqliteValueEncoding.ToUtcTicks(now);

                var updated = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

                if (updated == 0)
                {
                    throw new SagaConcurrencyException(item.Correlation);
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SagaInstanceSummary>> QueryAsync(
        SagaQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(filter.Take, 0);

        var sql = $"""
                   SELECT correlation_id, saga_type, tenant_id, optimistic_lock_version, is_completed, created_at, updated_at
                   FROM {_tableName}
                   WHERE (@saga_type IS NULL OR saga_type = @saga_type)
                       AND (@correlation_id IS NULL OR correlation_id = @correlation_id)
                       AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                       AND (@is_completed IS NULL OR is_completed = @is_completed)
                   ORDER BY updated_at DESC
                   LIMIT @take;
                   """;

        return await SqliteRetryExecutor.ExecuteAsync<IReadOnlyList<SagaInstanceSummary>>(
            async ct =>
            {
                var lease = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
                await using (lease.ConfigureAwait(false))
                {
                    using var command = CreateCommand(lease.Connection, null, sql);
                    AddOptionalParameter(command, "@saga_type", SqliteType.Text, filter.SagaDefinitionId);
                    AddOptionalParameter(command, "@correlation_id", SqliteType.Text, filter.CorrelationId);
                    AddOptionalParameter(command, "@tenant_id", SqliteType.Text, NormalizeTenantFilter(filter.TenantId));
                    AddOptionalParameter(
                        command,
                        "@is_completed",
                        SqliteType.Integer,
                        filter.IsCompleted.HasValue ? (filter.IsCompleted.Value ? 1 : 0) : null);
                    command.Parameters.Add("@take", SqliteType.Integer).Value = filter.Take;

                    List<SagaInstanceSummary> results = [];
                    using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);

                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        var tenantId = reader.GetString(2);

                        results.Add(new SagaInstanceSummary
                        {
                            Correlation = new SagaCorrelation
                            {
                                CorrelationId = reader.GetString(0),
                                SagaDefinitionId = reader.GetString(1),
                                TenantId = string.IsNullOrEmpty(tenantId) ? null : tenantId
                            },
                            Version = reader.GetInt32(3),
                            IsCompleted = reader.GetInt64(4) != 0,
                            CreatedAt = SqliteValueEncoding.FromUtcTicks(reader.GetInt64(5)),
                            UpdatedAt = SqliteValueEncoding.FromUtcTicks(reader.GetInt64(6))
                        });
                    }

                    return results;
                }
            },
            _connectionFactory.PragmaOptions,
            cancellationToken).ConfigureAwait(false);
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

        var sql = filter.Take is null
            ? $"""
               DELETE FROM {_tableName}
               WHERE (@saga_type IS NULL OR saga_type = @saga_type)
                   AND (@correlation_id IS NULL OR correlation_id = @correlation_id)
                   AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                   AND (@is_completed IS NULL OR is_completed = @is_completed)
                   AND (@completed_before IS NULL OR (is_completed = 1 AND updated_at < @completed_before));
               """
            : $"""
               DELETE FROM {_tableName}
               WHERE rowid IN (
                   SELECT rowid
                   FROM {_tableName}
                   WHERE (@saga_type IS NULL OR saga_type = @saga_type)
                       AND (@correlation_id IS NULL OR correlation_id = @correlation_id)
                       AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                       AND (@is_completed IS NULL OR is_completed = @is_completed)
                       AND (@completed_before IS NULL OR (is_completed = 1 AND updated_at < @completed_before))
                   ORDER BY updated_at ASC
                   LIMIT @batchSize
               );
               """;

        return await _connectionFactory.ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                using var command = CreateCommand(connection, transaction, sql);
                AddOptionalParameter(command, "@saga_type", SqliteType.Text, filter.SagaDefinitionId);
                AddOptionalParameter(command, "@correlation_id", SqliteType.Text, filter.CorrelationId);
                AddOptionalParameter(command, "@tenant_id", SqliteType.Text, NormalizeTenantFilter(filter.TenantId));
                AddOptionalParameter(
                    command,
                    "@is_completed",
                    SqliteType.Integer,
                    filter.IsCompleted.HasValue ? (filter.IsCompleted.Value ? 1 : 0) : null);
                AddOptionalParameter(
                    command,
                    "@completed_before",
                    SqliteType.Integer,
                    SqliteValueEncoding.ToNullableUtcTicks(filter.CompletedBefore));

                if (filter.Take is not null)
                {
                    command.Parameters.Add("@batchSize", SqliteType.Integer).Value = filter.Take.Value;
                }

                return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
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
    ///     Adds correlation, state, and timestamp parameters to one command.
    /// </summary>
    /// <param name="command">The command receiving parameters.</param>
    /// <param name="correlation">The saga correlation.</param>
    /// <param name="stateJson">The serialized state JSON.</param>
    /// <param name="now">The current timestamp.</param>
    /// <param name="appliedMessageId">The durable inbox message identifier applied by this save.</param>
    private static void AddCorrelationParameters(
        SqliteCommand command,
        SagaCorrelation correlation,
        string stateJson,
        DateTimeOffset now,
        Guid? appliedMessageId)
    {
        AddCorrelationKeyParameters(command, correlation);

        command.Parameters.Add("@state_json", SqliteType.Text).Value = stateJson;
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
