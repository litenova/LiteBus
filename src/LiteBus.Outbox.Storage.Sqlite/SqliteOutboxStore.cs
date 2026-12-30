using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.Sqlite;
using LiteBus.Storage.Sqlite.Stores;
using Microsoft.Data.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Stores and leases outbox envelopes in one SQLite table.
/// </summary>
/// <remarks>
///     Leasing runs in an immediate write transaction (<c>BEGIN IMMEDIATE</c>) and claims rows with <c>RETURNING</c>,
///     so concurrent publishers claim disjoint messages and expired publishing leases become eligible for another
///     publisher (at-least-once publication after worker failure). Each call opens its own connection through
///     <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> unless the call uses
///     <see cref="UseExistingConnection(SqliteConnection, SqliteTransaction)" /> to share a caller transaction.
/// </remarks>
public sealed class SqliteOutboxStore :
    IOutboxStore,
    ITransactionalOutboxStore,
    IOutboxProcessingStore,
    IOutboxOperationsStore,
    IOutboxTargetedLeaseStore
{
    private const string BatchSelectColumns = """
                                              message_id,
                                              contract_name,
                                              contract_version,
                                              payload,
                                              topic,
                                              created_at,
                                              visible_after,
                                              status,
                                              attempt_count,
                                              lease_owner,
                                              lease_expires_at,
                                              last_error,
                                              correlation_id,
                                              causation_id,
                                              tenant_id,
                                              idempotency_key,
                                              trace_context,
                                              published_at,
                                              lease_generation,
                                              last_attempted_at,
                                              first_failed_at,
                                              dead_lettered_at,
                                              last_lease_owner,
                                              error_type,
                                              handler
                                              """;

    private const int InsertBatchSize = 50;

    private const int DeleteBatchSize = 1000;

    private readonly SqliteConnectionFactory _connectionFactory;

    private readonly SqliteOutboxStoreOptions _options;

    private readonly string _tableName;

    private readonly SqliteOutboxWorkSignal? _workSignal;

    private readonly TimeProvider _timeProvider;

    private readonly bool _useExplicitClock;

    private readonly SqliteConnection? _transactionConnection;

    private readonly SqliteTransaction? _transaction;

    /// <summary>
    ///     Creates a store that opens a new connection per call through <paramref name="connectionFactory" />.
    /// </summary>
    /// <param name="connectionFactory">Factory that opens the connections this store uses.</param>
    /// <param name="options">Table name and schema startup options. <see langword="null" /> uses default options.</param>
    /// <param name="workSignal">Signal raised after a committed insert so a processor wakes without polling.</param>
    /// <param name="timeProvider">
    ///     Clock for lease visibility, lease expiry, renewal, and fallback terminal timestamps.
    ///     <see langword="null" /> or <see cref="TimeProvider.System" /> reads the system clock, so a skewed caller
    ///     timestamp in a lease request never leases future rows early.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    public SqliteOutboxStore(
        SqliteConnectionFactory connectionFactory,
        SqliteOutboxStoreOptions? options = null,
        SqliteOutboxWorkSignal? workSignal = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteOutboxStoreOptions();
        _connectionFactory = connectionFactory;
        _options = options;
        _tableName = SqliteIdentifier.Quote(options.TableName);
        _workSignal = workSignal;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _useExplicitClock = timeProvider is not null && !ReferenceEquals(timeProvider, TimeProvider.System);
    }

    private SqliteOutboxStore(
        SqliteConnectionFactory connectionFactory,
        SqliteOutboxStoreOptions options,
        string tableName,
        SqliteOutboxWorkSignal? workSignal,
        SqliteConnection? transactionConnection,
        SqliteTransaction? transaction,
        TimeProvider? timeProvider = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _tableName = tableName ?? throw new ArgumentNullException(nameof(tableName));
        _workSignal = workSignal;
        _transactionConnection = transactionConnection;
        _transaction = transaction;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _useExplicitClock = timeProvider is not null && !ReferenceEquals(timeProvider, TimeProvider.System);
    }

    /// <inheritdoc />
    public async Task<RequeueResult> RequeueAsync(IReadOnlyList<Guid> messageIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);

        if (messageIds.Count == 0)
        {
            return new RequeueResult(0, 0);
        }

        if (messageIds.Count == 1)
        {
            var singleSql = $"""
                             UPDATE {_tableName}
                             SET
                                 status = @pending_status,
                                 visible_after = NULL,
                                 attempt_count = 0,
                                 lease_owner = NULL,
                                 lease_expires_at = NULL,
                                 last_error = NULL,
                                 error_type = NULL,
                                 first_failed_at = NULL,
                                 dead_lettered_at = NULL
                             WHERE message_id = @message_id AND status = @dead_lettered_status;
                             """;

            var requeued = await ExecuteWriteAsync(
                async (connection, transaction, ct) =>
                {
                    using var command = CreateCommand(connection, transaction, singleSql);
                    command.Parameters.AddWithValue("@pending_status", (int) OutboxStatus.Pending);
                    command.Parameters.AddWithValue("@dead_lettered_status", (int) OutboxStatus.DeadLettered);
                    command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(messageIds[0]));
                    return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);

            return new RequeueResult(1, requeued);
        }

        var messageIdsJson = JsonSerializer.Serialize(messageIds.Select(SqliteValueEncoding.FormatGuid));
        var sql = $"""
                   UPDATE {_tableName}
                   SET
                       status = @pending_status,
                       visible_after = NULL,
                       attempt_count = 0,
                       lease_owner = NULL,
                       lease_expires_at = NULL,
                       last_error = NULL,
                       error_type = NULL,
                       first_failed_at = NULL,
                       dead_lettered_at = NULL
                   WHERE message_id IN (SELECT value FROM json_each(@message_ids_json))
                     AND status = @dead_lettered_status;
                   """;

        var batchRequeued = await ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                using var command = CreateCommand(connection, transaction, sql);
                command.Parameters.AddWithValue("@pending_status", (int) OutboxStatus.Pending);
                command.Parameters.AddWithValue("@dead_lettered_status", (int) OutboxStatus.DeadLettered);
                command.Parameters.AddWithValue("@message_ids_json", messageIdsJson);
                return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        return new RequeueResult(messageIds.Count, batchRequeued);
    }

    /// <inheritdoc />
    public async Task<int> DeletePublishedOlderThanAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default)
    {
        var deletedTotal = 0;
        var olderThanTicks = SqliteValueEncoding.ToUtcTicks(olderThan);

        var sql = $"""
                   DELETE FROM {_tableName}
                   WHERE rowid IN (
                       SELECT rowid
                       FROM {_tableName}
                       WHERE status = @published_status
                         AND COALESCE(published_at, created_at) < @older_than
                       LIMIT @batch_size
                   );
                   """;

        while (true)
        {
            var deleted = await ExecuteWriteAsync(
                async (connection, transaction, ct) =>
                {
                    using var command = CreateCommand(connection, transaction, sql);
                    command.Parameters.AddWithValue("@published_status", (int) OutboxStatus.Published);
                    command.Parameters.AddWithValue("@older_than", olderThanTicks);
                    command.Parameters.AddWithValue("@batch_size", DeleteBatchSize);
                    return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);

            deletedTotal += deleted;

            if (deleted < DeleteBatchSize)
            {
                return deletedTotal;
            }
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<OutboxStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        var sql = $"""
                   SELECT status, COUNT(*)
                   FROM {_tableName}
                   GROUP BY status;
                   """;

        return ExecuteReadAsync<IReadOnlyDictionary<OutboxStatus, int>>(
            async (connection, transaction, ct) =>
            {
                using var command = CreateCommand(connection, transaction, sql);
                using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                var counts = new Dictionary<OutboxStatus, int>();

                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    counts[(OutboxStatus) reader.GetInt32(0)] = reader.GetInt32(1);
                }

                return counts;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxFailureSummary>> GetFailureSummaryAsync(CancellationToken cancellationToken = default)
    {
        var sql = $"""
                   WITH counts AS (
                       SELECT
                           contract_name,
                           contract_version,
                           COUNT(*) FILTER (WHERE status = @failed_status) AS failed_count,
                           COUNT(*) FILTER (WHERE status = @dead_lettered_status) AS dead_lettered_count,
                           MAX(last_attempted_at) AS last_failed_at
                       FROM {_tableName}
                       WHERE status IN (@failed_status, @dead_lettered_status)
                       GROUP BY contract_name, contract_version
                   ),
                   ranked AS (
                       SELECT
                           contract_name,
                           contract_version,
                           last_error,
                           error_type,
                           ROW_NUMBER() OVER (
                               PARTITION BY contract_name, contract_version
                               ORDER BY last_attempted_at DESC NULLS LAST, created_at DESC, message_id DESC
                           ) AS row_num
                       FROM {_tableName}
                       WHERE status IN (@failed_status, @dead_lettered_status)
                   )
                   SELECT
                       counts.contract_name,
                       counts.contract_version,
                       counts.failed_count,
                       counts.dead_lettered_count,
                       ranked.last_error,
                       ranked.error_type,
                       counts.last_failed_at
                   FROM counts
                   JOIN ranked
                     ON ranked.contract_name = counts.contract_name
                    AND ranked.contract_version = counts.contract_version
                    AND ranked.row_num = 1
                   ORDER BY counts.last_failed_at DESC NULLS LAST, counts.contract_name ASC;
                   """;

        return ExecuteReadAsync<IReadOnlyList<OutboxFailureSummary>>(
            async (connection, transaction, ct) =>
            {
                using var command = CreateCommand(connection, transaction, sql);
                command.Parameters.AddWithValue("@failed_status", (int) OutboxStatus.Failed);
                command.Parameters.AddWithValue("@dead_lettered_status", (int) OutboxStatus.DeadLettered);

                using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                var summaries = new List<OutboxFailureSummary>();

                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    summaries.Add(ReadFailureSummary(reader));
                }

                return summaries;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreSchemaInfo> GetSchemaInfoAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return ExecuteReadAsync(
            async (connection, transaction, ct) =>
            {
                var context = SqliteSchemaOperationContext.ForVersionLookup(
                    connection,
                    transaction,
                    _options,
                    SqliteSchemaComponents.Outbox,
                    SqliteTableReference.ForStore(_options),
                    _options.Logger ?? NullSqliteSchemaLogger.Instance);

                var recordedVersion = await SqliteSchemaVersionStore.GetVersionAsync(context, ct)
                    .ConfigureAwait(false);

                var recorded = recordedVersion == 0
                    ? SqliteOutboxSchema.CurrentSchemaVersion
                    : recordedVersion;

                return new StoreSchemaInfo(
                    SqliteSchemaComponents.Outbox,
                    SqliteOutboxSchema.CurrentSchemaVersion,
                    recorded,
                    null,
                    _options.TableName);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<OutboxMessagePage> QueryAsync(
        OutboxMessageFilter filter,
        OutboxMessagePageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);
        ValidatePageSize(pageRequest.PageSize);

        var sql = $"""
                   SELECT
                       {BatchSelectColumns}
                   FROM {_tableName}
                   WHERE (@status_filter = 1 OR status IN (SELECT value FROM json_each(@statuses_json)))
                     AND (@message_id IS NULL OR message_id = @message_id)
                     AND (@message_ids_json IS NULL OR message_id IN (SELECT value FROM json_each(@message_ids_json)))
                     AND (@contract_name IS NULL OR contract_name = @contract_name)
                     AND (@topic IS NULL OR topic = @topic)
                     AND (@correlation_id IS NULL OR correlation_id = @correlation_id)
                     AND (@causation_id IS NULL OR causation_id = @causation_id)
                     AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                     AND (@created_after IS NULL OR created_at >= @created_after)
                     AND (@created_before IS NULL OR created_at <= @created_before)
                     AND (
                         @cursor_created_at IS NULL
                         OR (created_at, message_id) > (@cursor_created_at, @cursor_id)
                     )
                   ORDER BY created_at ASC, message_id ASC
                   LIMIT @page_size;
                   """;

        var envelopes = await ExecuteReadAsync(
            async (connection, transaction, ct) =>
            {
                using var command = CreateCommand(connection, transaction, sql);
                AddFilterParameters(command, filter);
                AddCursorParameters(command, pageRequest.Cursor);
                command.Parameters.AddWithValue("@page_size", pageRequest.PageSize + 1);
                return await ReadManyAsync(command, ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        return BuildPage(envelopes, pageRequest.PageSize);
    }

    /// <inheritdoc />
    public async Task<int> PurgeAsync(OutboxMessageFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var sql = $"""
                   DELETE FROM {_tableName}
                   WHERE rowid IN (
                       SELECT rowid
                       FROM {_tableName}
                       WHERE (@status_filter = 1 OR status IN (SELECT value FROM json_each(@statuses_json)))
                         AND (@message_id IS NULL OR message_id = @message_id)
                         AND (@message_ids_json IS NULL OR message_id IN (SELECT value FROM json_each(@message_ids_json)))
                         AND (@contract_name IS NULL OR contract_name = @contract_name)
                         AND (@topic IS NULL OR topic = @topic)
                         AND (@correlation_id IS NULL OR correlation_id = @correlation_id)
                         AND (@causation_id IS NULL OR causation_id = @causation_id)
                         AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                         AND (@created_after IS NULL OR created_at >= @created_after)
                         AND (@created_before IS NULL OR created_at <= @created_before)
                       LIMIT @batch_size
                   );
                   """;

        var deletedTotal = 0;

        while (true)
        {
            var deleted = await ExecuteWriteAsync(
                async (connection, transaction, ct) =>
                {
                    using var command = CreateCommand(connection, transaction, sql);
                    AddFilterParameters(command, filter);
                    command.Parameters.AddWithValue("@batch_size", DeleteBatchSize);
                    return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);

            deletedTotal += deleted;

            if (deleted < DeleteBatchSize)
            {
                return deletedTotal;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxEnvelope>> LeasePendingAsync(
        OutboxLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.BatchSize, 0);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);

        if (request.MaxPerTenant is { } maxPerTenant)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxPerTenant, 0);
            return await LeasePendingCappedAsync(request, maxPerTenant, cancellationToken).ConfigureAwait(false);
        }

        var sql = $"""
                   UPDATE {_tableName}
                   SET
                       status = @publishing_status,
                       lease_owner = @lease_owner,
                       lease_expires_at = @lease_expires_at,
                       lease_generation = lease_generation + 1,
                       attempt_count = attempt_count + 1,
                       last_attempted_at = @now_ticks,
                       last_lease_owner = @lease_owner
                   WHERE message_id IN (
                       SELECT message_id
                       FROM {_tableName}
                       WHERE (@tenant_id IS NULL OR tenant_id = @tenant_id)
                         AND (
                             (status IN (@pending_status, @failed_status) AND (visible_after IS NULL OR visible_after <= @now_ticks))
                             OR (status = @publishing_status AND lease_expires_at IS NOT NULL AND lease_expires_at <= @now_ticks)
                             OR (status = @publishing_status AND lease_expires_at IS NULL AND created_at < @stale_cutoff_ticks)
                         )
                       ORDER BY created_at ASC, message_id ASC
                       LIMIT @batch_size
                   )
                   RETURNING
                       {BatchSelectColumns};
                   """;

        var envelopes = await ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                var now = GetUtcNow();
                using var command = CreateCommand(connection, transaction, sql);
                command.Parameters.AddWithValue("@pending_status", (int) OutboxStatus.Pending);
                command.Parameters.AddWithValue("@failed_status", (int) OutboxStatus.Failed);
                command.Parameters.AddWithValue("@publishing_status", (int) OutboxStatus.Publishing);
                command.Parameters.AddWithValue("@batch_size", request.BatchSize);
                command.Parameters.AddWithValue("@lease_owner", request.LeaseOwner);
                command.Parameters.AddWithValue("@now_ticks", SqliteValueEncoding.ToUtcTicks(now));
                command.Parameters.AddWithValue("@lease_expires_at", SqliteValueEncoding.ToUtcTicks(now.Add(request.LeaseDuration)));
                command.Parameters.AddWithValue("@stale_cutoff_ticks", SqliteValueEncoding.ToUtcTicks(now.Subtract(request.LeaseDuration)));
                command.Parameters.AddWithValue("@tenant_id", (object?) NormalizeTenantFilter(request.TenantId) ?? DBNull.Value);

                return await ReadManyAsync(command, ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        return [.. envelopes.OrderBy(static envelope => envelope.CreatedAt).ThenBy(static envelope => envelope.Id)];
    }

    private async Task<IReadOnlyList<OutboxEnvelope>> LeasePendingCappedAsync(
        OutboxLeaseRequest request,
        int maxPerTenant,
        CancellationToken cancellationToken)
    {
        var sql = $"""
                   WITH ranked AS (
                       SELECT
                           message_id,
                           created_at,
                           ROW_NUMBER() OVER (
                               PARTITION BY COALESCE(tenant_id, '')
                               ORDER BY created_at ASC, message_id ASC
                           ) AS tenant_sequence
                       FROM {_tableName}
                       WHERE (@tenant_id IS NULL OR tenant_id = @tenant_id)
                         AND (
                             (status IN (@pending_status, @failed_status) AND (visible_after IS NULL OR visible_after <= @now_ticks))
                             OR (status = @publishing_status AND lease_expires_at IS NOT NULL AND lease_expires_at <= @now_ticks)
                             OR (status = @publishing_status AND lease_expires_at IS NULL AND created_at < @stale_cutoff_ticks)
                         )
                   )
                   UPDATE {_tableName}
                   SET
                       status = @publishing_status,
                       lease_owner = @lease_owner,
                       lease_expires_at = @lease_expires_at,
                       lease_generation = lease_generation + 1,
                       attempt_count = attempt_count + 1,
                       last_attempted_at = @now_ticks,
                       last_lease_owner = @lease_owner
                   WHERE message_id IN (
                       SELECT message_id
                       FROM ranked
                       WHERE tenant_sequence <= @max_per_tenant
                       ORDER BY created_at ASC, message_id ASC
                       LIMIT @batch_size
                   )
                   RETURNING
                       {BatchSelectColumns};
                   """;

        var envelopes = await ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                var now = GetUtcNow();
                using var command = CreateCommand(connection, transaction, sql);
                command.Parameters.AddWithValue("@pending_status", (int) OutboxStatus.Pending);
                command.Parameters.AddWithValue("@failed_status", (int) OutboxStatus.Failed);
                command.Parameters.AddWithValue("@publishing_status", (int) OutboxStatus.Publishing);
                command.Parameters.AddWithValue("@batch_size", request.BatchSize);
                command.Parameters.AddWithValue("@lease_owner", request.LeaseOwner);
                command.Parameters.AddWithValue("@now_ticks", SqliteValueEncoding.ToUtcTicks(now));
                command.Parameters.AddWithValue("@lease_expires_at", SqliteValueEncoding.ToUtcTicks(now.Add(request.LeaseDuration)));
                command.Parameters.AddWithValue("@stale_cutoff_ticks", SqliteValueEncoding.ToUtcTicks(now.Subtract(request.LeaseDuration)));
                command.Parameters.AddWithValue("@max_per_tenant", maxPerTenant);
                command.Parameters.AddWithValue("@tenant_id", (object?) NormalizeTenantFilter(request.TenantId) ?? DBNull.Value);

                return await ReadManyAsync(command, ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        return [.. envelopes.OrderBy(static envelope => envelope.CreatedAt).ThenBy(static envelope => envelope.Id)];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxEnvelope>> LeaseByIdAsync(
        OutboxTargetedLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.MessageIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);

        if (request.MessageIds.Count == 0)
        {
            return [];
        }

        var messageIdsJson = JsonSerializer.Serialize(request.MessageIds.Select(SqliteValueEncoding.FormatGuid));
        var sql = $"""
                   UPDATE {_tableName}
                   SET
                       status = @publishing_status,
                       lease_owner = @lease_owner,
                       lease_expires_at = @lease_expires_at,
                       lease_generation = lease_generation + 1,
                       attempt_count = attempt_count + 1,
                       last_attempted_at = @now_ticks,
                       last_lease_owner = @lease_owner
                   WHERE message_id IN (
                       SELECT message_id
                       FROM {_tableName}
                       WHERE message_id IN (SELECT value FROM json_each(@message_ids_json))
                         AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                         AND (
                             status IN (@pending_status, @failed_status)
                             OR (status = @publishing_status AND lease_expires_at IS NOT NULL AND lease_expires_at <= @now_ticks)
                             OR (status = @publishing_status AND lease_expires_at IS NULL AND created_at < @stale_cutoff_ticks)
                         )
                   )
                   RETURNING
                       {BatchSelectColumns};
                   """;

        return await ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                var now = GetUtcNow();
                using var command = CreateCommand(connection, transaction, sql);
                command.Parameters.AddWithValue("@pending_status", (int) OutboxStatus.Pending);
                command.Parameters.AddWithValue("@failed_status", (int) OutboxStatus.Failed);
                command.Parameters.AddWithValue("@publishing_status", (int) OutboxStatus.Publishing);
                command.Parameters.AddWithValue("@message_ids_json", messageIdsJson);
                command.Parameters.AddWithValue("@lease_owner", request.LeaseOwner);
                command.Parameters.AddWithValue("@now_ticks", SqliteValueEncoding.ToUtcTicks(now));
                command.Parameters.AddWithValue("@lease_expires_at", SqliteValueEncoding.ToUtcTicks(now.Add(request.LeaseDuration)));
                command.Parameters.AddWithValue("@stale_cutoff_ticks", SqliteValueEncoding.ToUtcTicks(now.Subtract(request.LeaseDuration)));
                command.Parameters.AddWithValue("@tenant_id", (object?) NormalizeTenantFilter(request.TenantId) ?? DBNull.Value);

                return await ReadManyAsync(command, ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> RenewLeaseAsync(
        LeaseRenewalRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);

        var sql = $"""
                   UPDATE {_tableName}
                   SET lease_expires_at = @lease_expires_at
                   WHERE message_id = @message_id
                     AND status = @publishing_status
                     AND lease_owner = @lease_owner
                     AND lease_generation = @lease_generation;
                   """;

        var affected = await ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                var expiresAt = GetUtcNow().Add(request.LeaseDuration);
                using var command = CreateCommand(connection, transaction, sql);
                command.Parameters.AddWithValue("@lease_expires_at", SqliteValueEncoding.ToUtcTicks(expiresAt));
                command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(request.MessageId));
                command.Parameters.AddWithValue("@publishing_status", (int) OutboxStatus.Publishing);
                command.Parameters.AddWithValue("@lease_owner", request.LeaseOwner);
                command.Parameters.AddWithValue("@lease_generation", request.LeaseGeneration);

                return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<bool> ReleaseLeaseAsync(
        LeaseReleaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);

        var sql = $"""
                   UPDATE {_tableName}
                   SET
                       status = CASE WHEN last_error IS NULL THEN @pending_status ELSE @failed_status END,
                       lease_owner = NULL,
                       lease_expires_at = NULL,
                       attempt_count = MAX(attempt_count - 1, 0)
                   WHERE message_id = @message_id
                     AND status = @publishing_status
                     AND lease_owner = @lease_owner
                     AND lease_generation = @lease_generation;
                   """;

        var affected = await ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                using var command = CreateCommand(connection, transaction, sql);
                command.Parameters.AddWithValue("@pending_status", (int) OutboxStatus.Pending);
                command.Parameters.AddWithValue("@failed_status", (int) OutboxStatus.Failed);
                command.Parameters.AddWithValue("@publishing_status", (int) OutboxStatus.Publishing);
                command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(request.MessageId));
                command.Parameters.AddWithValue("@lease_owner", request.LeaseOwner);
                command.Parameters.AddWithValue("@lease_generation", request.LeaseGeneration);

                return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<bool> ReleaseByIdAsync(
        OutboxTargetedReleaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);

        var sql = $"""
                   UPDATE {_tableName}
                   SET
                       status = CASE WHEN last_error IS NULL THEN @pending_status ELSE @failed_status END,
                       lease_owner = NULL,
                       lease_expires_at = NULL,
                       attempt_count = MAX(attempt_count - 1, 0),
                       visible_after = @visible_after
                   WHERE message_id = @message_id
                     AND status = @publishing_status
                     AND lease_owner = @lease_owner
                     AND lease_generation = @lease_generation;
                   """;

        var affected = await ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                using var command = CreateCommand(connection, transaction, sql);
                command.Parameters.AddWithValue("@pending_status", (int) OutboxStatus.Pending);
                command.Parameters.AddWithValue("@failed_status", (int) OutboxStatus.Failed);
                command.Parameters.AddWithValue("@publishing_status", (int) OutboxStatus.Publishing);
                command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(request.MessageId));
                command.Parameters.AddWithValue("@lease_owner", request.LeaseOwner);
                command.Parameters.AddWithValue("@lease_generation", request.LeaseGeneration);
                command.Parameters.AddWithValue("@visible_after", SqliteValueEncoding.ToUtcTicks(request.VisibleAfter));

                return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<PersistResult> PersistAsync(
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        if (envelopes.Count == 0)
        {
            return PersistResult.Empty;
        }

        List<OutboxEnvelope>? published = null;
        List<OutboxEnvelope>? failed = null;
        List<OutboxEnvelope>? deadLettered = null;

        foreach (var envelope in envelopes)
        {
            switch (envelope.Status)
            {
                case OutboxStatus.Published:
                    (published ??= []).Add(envelope);
                    break;

                case OutboxStatus.Failed:
                    (failed ??= []).Add(envelope);
                    break;

                case OutboxStatus.DeadLettered:
                    (deadLettered ??= []).Add(envelope);
                    break;

                default:
                    throw new InvalidOperationException(
                        $"Envelope '{envelope.Id}' has unexpected status '{envelope.Status}' in PersistAsync. " +
                        "Only Published, Failed, and DeadLettered are valid outcomes.");
            }
        }

        return await ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                var persistedMessageIds = new HashSet<Guid>();

                if (published is not null)
                {
                    persistedMessageIds.UnionWith(
                        await PersistPublishedAsync(connection, transaction, published, ct).ConfigureAwait(false));
                }

                if (failed is not null)
                {
                    persistedMessageIds.UnionWith(
                        await PersistFailedAsync(connection, transaction, failed, ct).ConfigureAwait(false));
                }

                if (deadLettered is not null)
                {
                    persistedMessageIds.UnionWith(
                        await PersistDeadLetteredAsync(connection, transaction, deadLettered, ct).ConfigureAwait(false));
                }

                var messageIds = envelopes.Select(static envelope => envelope.Id).ToArray();
                return PersistResult.FromMessageIds(messageIds, persistedMessageIds);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OutboxAppendResult> AddAsync(OutboxEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var result = await ExecuteWriteAsync(
            (connection, transaction, ct) => AddCoreAsync(connection, transaction, envelope, ct),
            cancellationToken).ConfigureAwait(false);

        if (_transactionConnection is null && result.Outcome == OutboxEnqueueOutcome.Enqueued)
        {
            _workSignal?.Signal();
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxAppendResult>> AddBatchAsync(
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        if (envelopes.Count == 0)
        {
            return [];
        }

        if (envelopes.Count == 1)
        {
            return [await AddAsync(envelopes[0], cancellationToken).ConfigureAwait(false)];
        }

        var results = await ExecuteWriteAsync(
            (connection, transaction, ct) => AddBatchCoreAsync(connection, transaction, envelopes, ct),
            cancellationToken).ConfigureAwait(false);

        if (_transactionConnection is null && results.Any(static r => r.Outcome == OutboxEnqueueOutcome.Enqueued))
        {
            _workSignal?.Signal();
        }

        return results;
    }

    /// <summary>
    ///     Creates a store that runs commands on an existing open connection and transaction.
    /// </summary>
    /// <param name="connection">The open connection that owns the command lifetime. The caller keeps ownership.</param>
    /// <param name="transaction">The transaction that contains every write from the returned store.</param>
    /// <returns>A store bound to the supplied connection and transaction.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> or <paramref name="transaction" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><paramref name="transaction" /> does not belong to <paramref name="connection" />.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="connection" /> is not open.</exception>
    public ITransactionalOutboxStore UseExistingConnection(SqliteConnection connection, SqliteTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (!ReferenceEquals(transaction.Connection, connection))
        {
            throw new ArgumentException("The supplied transaction must belong to the supplied connection.", nameof(transaction));
        }

        if (connection.State != ConnectionState.Open)
        {
            throw new InvalidOperationException("The supplied connection must already be open.");
        }

        return new SqliteOutboxStore(_connectionFactory, _options, _tableName, _workSignal, connection, transaction, _timeProvider);
    }

    /// <summary>
    ///     Determines whether a strict replay describes the same outbox submission.
    /// </summary>
    /// <param name="requested">The incoming envelope.</param>
    /// <param name="stored">The existing envelope.</param>
    /// <returns><see langword="true" /> when identity and message content match.</returns>
    internal static bool HasSameSubmission(OutboxEnvelope requested, OutboxEnvelope stored)
    {
        return requested.Id == stored.Id &&
               requested.ContractVersion == stored.ContractVersion &&
               string.Equals(requested.ContractName, stored.ContractName, StringComparison.Ordinal) &&
               string.Equals(requested.Payload, stored.Payload, StringComparison.Ordinal) &&
               string.Equals(requested.Topic, stored.Topic, StringComparison.Ordinal) &&
               string.Equals(requested.Handler, stored.Handler, StringComparison.Ordinal) &&
               string.Equals(requested.IdempotencyKey, stored.IdempotencyKey, StringComparison.Ordinal) &&
               string.Equals(requested.CorrelationId, stored.CorrelationId, StringComparison.Ordinal) &&
               string.Equals(requested.CausationId, stored.CausationId, StringComparison.Ordinal) &&
               string.Equals(
                   DurableTenantId.Normalize(requested.TenantId),
                   DurableTenantId.Normalize(stored.TenantId),
                   StringComparison.Ordinal);
    }

    private async Task<OutboxAppendResult> AddCoreAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        OutboxEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var sql = $"""
                   INSERT INTO {_tableName} (
                       message_id,
                       contract_name,
                       contract_version,
                       payload,
                       topic,
                       handler,
                       created_at,
                       visible_after,
                       status,
                       attempt_count,
                       lease_owner,
                       lease_expires_at,
                       last_error,
                       correlation_id,
                       causation_id,
                       tenant_id,
                       idempotency_key,
                       trace_context,
                       lease_generation)
                   VALUES (
                       @message_id,
                       @contract_name,
                       @contract_version,
                       @payload,
                       @topic,
                       @handler,
                       @created_at,
                       @visible_after,
                       @status,
                       @attempt_count,
                       @lease_owner,
                       @lease_expires_at,
                       @last_error,
                       @correlation_id,
                       @causation_id,
                       @tenant_id,
                       @idempotency_key,
                       @trace_context,
                       @lease_generation)
                   ON CONFLICT DO NOTHING
                   RETURNING
                       {BatchSelectColumns};
                   """;

        using var command = CreateCommand(connection, transaction, sql);
        AddEnvelopeParameters(command, envelope);

        var storedEnvelope = await ReadSingleOrDefaultAsync(command, cancellationToken).ConfigureAwait(false);

        if (storedEnvelope is not null)
        {
            return new OutboxAppendResult(storedEnvelope, OutboxEnqueueOutcome.Enqueued);
        }

        var existing = await FindExistingAsync(
                connection,
                transaction,
                envelope.Id,
                envelope.TenantId,
                envelope.IdempotencyKey,
                cancellationToken)
            .ConfigureAwait(false);

        if (envelope.IdempotencyConflictMode == IdempotencyConflictMode.Strict &&
            !HasSameSubmission(envelope, existing))
        {
            throw new IdempotencyConflictException(
                $"An outbox message with idempotency key '{envelope.IdempotencyKey}' or message id '{envelope.Id}' already exists.");
        }

        return new OutboxAppendResult(existing, OutboxEnqueueOutcome.AlreadyEnqueued);
    }

    private async Task<IReadOnlyList<OutboxAppendResult>> AddBatchCoreAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (envelopes.Any(static envelope => envelope.IdempotencyConflictMode == IdempotencyConflictMode.Strict))
        {
            var strictResults = new OutboxAppendResult[envelopes.Count];

            for (var index = 0; index < envelopes.Count; index++)
            {
                strictResults[index] = await AddCoreAsync(connection, transaction, envelopes[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            return strictResults;
        }

        List<OutboxEnvelope> inserted = [];

        for (var offset = 0; offset < envelopes.Count; offset += InsertBatchSize)
        {
            var chunkSize = Math.Min(InsertBatchSize, envelopes.Count - offset);
            var valueClauses = new StringBuilder();

            for (var index = 0; index < chunkSize; index++)
            {
                if (index > 0)
                {
                    valueClauses.Append(',');
                }

                valueClauses.Append(
                    CultureInfo.InvariantCulture,
                    $"(@message_id_{index}, @contract_name_{index}, @contract_version_{index}, @payload_{index}, " +
                    $"@topic_{index}, @handler_{index}, @created_at_{index}, @visible_after_{index}, @status_{index}, @attempt_count_{index}, " +
                    $"@lease_owner_{index}, @lease_expires_at_{index}, @last_error_{index}, @correlation_id_{index}, " +
                    $"@causation_id_{index}, @tenant_id_{index}, @idempotency_key_{index}, @trace_context_{index}, " +
                    $"@lease_generation_{index})");
            }

            var sql = $"""
                       INSERT INTO {_tableName} (
                           message_id,
                           contract_name,
                           contract_version,
                           payload,
                           topic,
                           handler,
                           created_at,
                           visible_after,
                           status,
                           attempt_count,
                           lease_owner,
                           lease_expires_at,
                           last_error,
                           correlation_id,
                           causation_id,
                           tenant_id,
                           idempotency_key,
                           trace_context,
                           lease_generation)
                       VALUES {valueClauses}
                       ON CONFLICT DO NOTHING
                       RETURNING
                           {BatchSelectColumns};
                       """;

            using var command = CreateCommand(connection, transaction, sql);

            for (var index = 0; index < chunkSize; index++)
            {
                AddEnvelopeParameters(command, envelopes[offset + index], index);
            }

            var chunkInserted = await ReadManyAsync(command, cancellationToken).ConfigureAwait(false);
            inserted.AddRange(chunkInserted);
        }

        var insertedById = inserted.ToDictionary(static envelope => envelope.Id);
        var results = new OutboxAppendResult[envelopes.Count];
        var assignedInsertedIds = new HashSet<Guid>();
        var missingKeys = new List<SqliteBatchIdempotencyLookup.LookupKey>();

        for (var index = 0; index < envelopes.Count; index++)
        {
            var envelope = envelopes[index];

            if (insertedById.TryGetValue(envelope.Id, out var accepted) &&
                assignedInsertedIds.Add(envelope.Id))
            {
                results[index] = new OutboxAppendResult(accepted, OutboxEnqueueOutcome.Enqueued);
                continue;
            }

            missingKeys.Add(new SqliteBatchIdempotencyLookup.LookupKey(
                envelope.Id,
                envelope.TenantId,
                envelope.IdempotencyKey));
        }

        if (missingKeys.Count > 0)
        {
            var resolved = await SqliteBatchIdempotencyLookup.ResolveAsync(
                    () => CreateCommand(connection, transaction),
                    _tableName,
                    BatchSelectColumns,
                    missingKeys,
                    ReadEnvelope,
                    static envelope => envelope.Id,
                    static envelope => envelope.TenantId,
                    static envelope => envelope.IdempotencyKey,
                    cancellationToken)
                .ConfigureAwait(false);

            for (var index = 0; index < envelopes.Count; index++)
            {
                if (results[index] is not null)
                {
                    continue;
                }

                var envelope = envelopes[index];

                var existing = resolved.TryGetValue(envelope.Id, out var resolvedEnvelope)
                    ? resolvedEnvelope
                    : await FindExistingAsync(
                        connection,
                        transaction,
                        envelope.Id,
                        envelope.TenantId,
                        envelope.IdempotencyKey,
                        cancellationToken).ConfigureAwait(false);

                ThrowIfCrossTenantMessageIdHit(envelope.Id, envelope.TenantId, existing);

                results[index] = new OutboxAppendResult(
                    existing,
                    OutboxEnqueueOutcome.AlreadyEnqueued);
            }
        }

        return results;
    }

    private async Task<HashSet<Guid>> PersistPublishedAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        List<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (envelopes.Count == 1)
        {
            var envelope = envelopes[0];

            var sql = $"""
                       UPDATE {_tableName}
                       SET
                           status = @published_status,
                           lease_owner = NULL,
                           last_lease_owner = @owner,
                           lease_expires_at = NULL,
                           last_error = NULL,
                           error_type = NULL,
                           published_at = @published_at
                       WHERE message_id = @message_id
                         AND status = @in_flight_status
                         AND lease_owner = @owner
                         AND lease_generation = @lease_generation
                       RETURNING message_id;
                       """;

            using var command = CreateCommand(connection, transaction, sql);
            command.Parameters.AddWithValue("@published_status", (int) OutboxStatus.Published);
            command.Parameters.AddWithValue("@in_flight_status", (int) OutboxStatus.Publishing);
            command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(envelope.Id));
            command.Parameters.AddWithValue("@owner", (object?) envelope.LeaseOwner ?? DBNull.Value);
            command.Parameters.AddWithValue("@lease_generation", envelope.LeaseGeneration);
            command.Parameters.AddWithValue("@published_at", SqliteValueEncoding.ToUtcTicks(ResolvePublishedAt(envelope)));
            return await ExecuteTerminalUpdateWithReturningAsync(command, cancellationToken).ConfigureAwait(false);
        }

        var itemsJson = JsonSerializer.Serialize(envelopes.Select(envelope => new
        {
            message_id = SqliteValueEncoding.FormatGuid(envelope.Id),
            lease_owner = envelope.LeaseOwner,
            lease_generation = envelope.LeaseGeneration,
            published_at = SqliteValueEncoding.ToUtcTicks(ResolvePublishedAt(envelope))
        }));

        var batchSql = $"""
                        UPDATE {_tableName}
                        SET
                            status = @published_status,
                            lease_owner = NULL,
                            last_lease_owner = json_extract(item.value, '$.lease_owner'),
                            lease_expires_at = NULL,
                            last_error = NULL,
                            error_type = NULL,
                            published_at = json_extract(item.value, '$.published_at')
                        FROM json_each(@items) AS item
                        WHERE {_tableName}.message_id = json_extract(item.value, '$.message_id')
                          AND {_tableName}.status = @in_flight_status
                          AND {_tableName}.lease_owner = json_extract(item.value, '$.lease_owner')
                          AND {_tableName}.lease_generation = json_extract(item.value, '$.lease_generation')
                        RETURNING message_id;
                        """;

        using var batchCommand = CreateCommand(connection, transaction, batchSql);
        batchCommand.Parameters.AddWithValue("@published_status", (int) OutboxStatus.Published);
        batchCommand.Parameters.AddWithValue("@in_flight_status", (int) OutboxStatus.Publishing);
        batchCommand.Parameters.AddWithValue("@items", itemsJson);
        return await ExecuteTerminalUpdateWithReturningAsync(batchCommand, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HashSet<Guid>> PersistFailedAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        List<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (envelopes.Count == 1)
        {
            var envelope = envelopes[0];

            var sql = $"""
                       UPDATE {_tableName}
                       SET
                           status = @failed_status,
                           visible_after = @visible_after,
                           lease_owner = NULL,
                           last_lease_owner = @owner,
                           lease_expires_at = NULL,
                           last_error = @last_error,
                           error_type = @error_type,
                           first_failed_at = COALESCE(first_failed_at, @first_failed_at)
                       WHERE message_id = @message_id
                         AND status = @in_flight_status
                         AND lease_owner = @owner
                         AND lease_generation = @lease_generation
                       RETURNING message_id;
                       """;

            using var command = CreateCommand(connection, transaction, sql);
            command.Parameters.AddWithValue("@failed_status", (int) OutboxStatus.Failed);
            command.Parameters.AddWithValue("@in_flight_status", (int) OutboxStatus.Publishing);
            command.Parameters.AddWithValue("@visible_after", (object?) SqliteValueEncoding.ToNullableUtcTicks(envelope.VisibleAfter) ?? DBNull.Value);
            command.Parameters.AddWithValue("@last_error", (object?) envelope.LastError ?? DBNull.Value);
            command.Parameters.AddWithValue("@error_type", (object?) envelope.ErrorType ?? DBNull.Value);
            command.Parameters.AddWithValue("@first_failed_at", SqliteValueEncoding.ToUtcTicks(ResolveFirstFailedAt(envelope)));
            command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(envelope.Id));
            command.Parameters.AddWithValue("@owner", (object?) envelope.LeaseOwner ?? DBNull.Value);
            command.Parameters.AddWithValue("@lease_generation", envelope.LeaseGeneration);
            return await ExecuteTerminalUpdateWithReturningAsync(command, cancellationToken).ConfigureAwait(false);
        }

        var itemsJson = JsonSerializer.Serialize(envelopes.Select(envelope => new
        {
            message_id = SqliteValueEncoding.FormatGuid(envelope.Id),
            lease_owner = envelope.LeaseOwner,
            lease_generation = envelope.LeaseGeneration,
            visible_after = SqliteValueEncoding.ToNullableUtcTicks(envelope.VisibleAfter),
            last_error = envelope.LastError,
            error_type = envelope.ErrorType,
            first_failed_at = SqliteValueEncoding.ToUtcTicks(ResolveFirstFailedAt(envelope))
        }));

        var batchSql = $"""
                        UPDATE {_tableName}
                        SET
                            status = @failed_status,
                            visible_after = json_extract(item.value, '$.visible_after'),
                            lease_owner = NULL,
                            last_lease_owner = json_extract(item.value, '$.lease_owner'),
                            lease_expires_at = NULL,
                            last_error = json_extract(item.value, '$.last_error'),
                            error_type = json_extract(item.value, '$.error_type'),
                            first_failed_at = COALESCE({_tableName}.first_failed_at, json_extract(item.value, '$.first_failed_at'))
                        FROM json_each(@items) AS item
                        WHERE {_tableName}.message_id = json_extract(item.value, '$.message_id')
                          AND {_tableName}.status = @in_flight_status
                          AND {_tableName}.lease_owner = json_extract(item.value, '$.lease_owner')
                          AND {_tableName}.lease_generation = json_extract(item.value, '$.lease_generation')
                        RETURNING message_id;
                        """;

        using var batchCommand = CreateCommand(connection, transaction, batchSql);
        batchCommand.Parameters.AddWithValue("@failed_status", (int) OutboxStatus.Failed);
        batchCommand.Parameters.AddWithValue("@in_flight_status", (int) OutboxStatus.Publishing);
        batchCommand.Parameters.AddWithValue("@items", itemsJson);
        return await ExecuteTerminalUpdateWithReturningAsync(batchCommand, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HashSet<Guid>> PersistDeadLetteredAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        List<OutboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (envelopes.Count == 1)
        {
            var envelope = envelopes[0];

            var sql = $"""
                       UPDATE {_tableName}
                       SET
                           status = @dead_lettered_status,
                           lease_owner = NULL,
                           last_lease_owner = @owner,
                           lease_expires_at = NULL,
                           last_error = @last_error,
                           error_type = @error_type,
                           first_failed_at = COALESCE(first_failed_at, @first_failed_at),
                           dead_lettered_at = @dead_lettered_at
                       WHERE message_id = @message_id
                         AND status = @in_flight_status
                         AND lease_owner = @owner
                         AND lease_generation = @lease_generation
                       RETURNING message_id;
                       """;

            using var command = CreateCommand(connection, transaction, sql);
            command.Parameters.AddWithValue("@dead_lettered_status", (int) OutboxStatus.DeadLettered);
            command.Parameters.AddWithValue("@in_flight_status", (int) OutboxStatus.Publishing);
            command.Parameters.AddWithValue("@last_error", (object?) envelope.LastError ?? DBNull.Value);
            command.Parameters.AddWithValue("@error_type", (object?) envelope.ErrorType ?? DBNull.Value);
            command.Parameters.AddWithValue("@first_failed_at", SqliteValueEncoding.ToUtcTicks(ResolveFirstFailedAt(envelope)));
            command.Parameters.AddWithValue("@dead_lettered_at", SqliteValueEncoding.ToUtcTicks(ResolveDeadLetteredAt(envelope)));
            command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(envelope.Id));
            command.Parameters.AddWithValue("@owner", (object?) envelope.LeaseOwner ?? DBNull.Value);
            command.Parameters.AddWithValue("@lease_generation", envelope.LeaseGeneration);
            return await ExecuteTerminalUpdateWithReturningAsync(command, cancellationToken).ConfigureAwait(false);
        }

        var itemsJson = JsonSerializer.Serialize(envelopes.Select(envelope => new
        {
            message_id = SqliteValueEncoding.FormatGuid(envelope.Id),
            lease_owner = envelope.LeaseOwner,
            lease_generation = envelope.LeaseGeneration,
            last_error = envelope.LastError,
            error_type = envelope.ErrorType,
            first_failed_at = SqliteValueEncoding.ToUtcTicks(ResolveFirstFailedAt(envelope)),
            dead_lettered_at = SqliteValueEncoding.ToUtcTicks(ResolveDeadLetteredAt(envelope))
        }));

        var batchSql = $"""
                        UPDATE {_tableName}
                        SET
                            status = @dead_lettered_status,
                            lease_owner = NULL,
                            last_lease_owner = json_extract(item.value, '$.lease_owner'),
                            lease_expires_at = NULL,
                            last_error = json_extract(item.value, '$.last_error'),
                            error_type = json_extract(item.value, '$.error_type'),
                            first_failed_at = COALESCE({_tableName}.first_failed_at, json_extract(item.value, '$.first_failed_at')),
                            dead_lettered_at = json_extract(item.value, '$.dead_lettered_at')
                        FROM json_each(@items) AS item
                        WHERE {_tableName}.message_id = json_extract(item.value, '$.message_id')
                          AND {_tableName}.status = @in_flight_status
                          AND {_tableName}.lease_owner = json_extract(item.value, '$.lease_owner')
                          AND {_tableName}.lease_generation = json_extract(item.value, '$.lease_generation')
                        RETURNING message_id;
                        """;

        using var batchCommand = CreateCommand(connection, transaction, batchSql);
        batchCommand.Parameters.AddWithValue("@dead_lettered_status", (int) OutboxStatus.DeadLettered);
        batchCommand.Parameters.AddWithValue("@in_flight_status", (int) OutboxStatus.Publishing);
        batchCommand.Parameters.AddWithValue("@items", itemsJson);
        return await ExecuteTerminalUpdateWithReturningAsync(batchCommand, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<HashSet<Guid>> ExecuteTerminalUpdateWithReturningAsync(
        SqliteCommand command,
        CancellationToken cancellationToken)
    {
        var persistedMessageIds = new HashSet<Guid>();

        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            persistedMessageIds.Add(SqliteValueEncoding.ParseGuid(reader.GetString(0)));
        }

        return persistedMessageIds;
    }

    private async Task<OutboxEnvelope> FindExistingAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Guid messageId,
        string? tenantId,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        return await FindExistingOrDefaultAsync(
                connection,
                transaction,
                messageId,
                tenantId,
                idempotencyKey,
                cancellationToken).ConfigureAwait(false) ??
               throw new InvalidOperationException("The outbox insert was skipped but the existing message could not be found.");
    }

    private async Task<OutboxEnvelope?> FindExistingOrDefaultAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Guid messageId,
        string? tenantId,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var (sql, requiresTenantParameter) = SqliteIdempotencyResolution.BuildFindExistingSql(
            _tableName,
            BatchSelectColumns,
            idempotencyKey);

        using var command = CreateCommand(connection, transaction, sql);
        command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(messageId));

        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            command.Parameters.AddWithValue("@idempotency_key", idempotencyKey);
        }

        if (requiresTenantParameter)
        {
            command.Parameters.AddWithValue(
                "@tenant_id",
                SqliteIdempotencyResolution.NormalizeTenantParameter(tenantId));
        }

        var existing = await ReadSingleOrDefaultAsync(command, cancellationToken).ConfigureAwait(false);

        if (existing is not null)
        {
            ThrowIfCrossTenantMessageIdHit(messageId, tenantId, existing);
        }

        return existing;
    }

    private static void ThrowIfCrossTenantMessageIdHit(Guid messageId, string? tenantId, OutboxEnvelope existing)
    {
        var requestedTenant = DurableTenantId.Normalize(tenantId);
        var storedTenant = DurableTenantId.Normalize(existing.TenantId);

        if (!string.Equals(requestedTenant, storedTenant, StringComparison.Ordinal))
        {
            throw new IdempotencyConflictException(
                $"An outbox message with message id '{messageId}' already exists for a different tenant.");
        }
    }

    private static void AddEnvelopeParameters(SqliteCommand command, OutboxEnvelope envelope)
    {
        AddEnvelopeParameters(command, envelope, null);
    }

    private static void AddEnvelopeParameters(SqliteCommand command, OutboxEnvelope envelope, int? parameterSuffix)
    {
        var suffix = parameterSuffix is null ? string.Empty : $"_{parameterSuffix}";

        command.Parameters.AddWithValue($"@message_id{suffix}", SqliteValueEncoding.FormatGuid(envelope.Id));
        command.Parameters.AddWithValue($"@contract_name{suffix}", envelope.ContractName);
        command.Parameters.AddWithValue($"@contract_version{suffix}", envelope.ContractVersion);
        command.Parameters.AddWithValue($"@payload{suffix}", envelope.Payload);
        command.Parameters.AddWithValue($"@topic{suffix}", (object?) envelope.Topic ?? DBNull.Value);
        command.Parameters.AddWithValue($"@handler{suffix}", (object?) envelope.Handler ?? DBNull.Value);
        command.Parameters.AddWithValue($"@created_at{suffix}", SqliteValueEncoding.ToUtcTicks(envelope.CreatedAt));
        command.Parameters.AddWithValue($"@visible_after{suffix}", (object?) SqliteValueEncoding.ToNullableUtcTicks(envelope.VisibleAfter) ?? DBNull.Value);
        command.Parameters.AddWithValue($"@status{suffix}", (int) envelope.Status);
        command.Parameters.AddWithValue($"@attempt_count{suffix}", envelope.AttemptCount);
        command.Parameters.AddWithValue($"@lease_owner{suffix}", (object?) envelope.LeaseOwner ?? DBNull.Value);
        command.Parameters.AddWithValue($"@lease_expires_at{suffix}", (object?) SqliteValueEncoding.ToNullableUtcTicks(envelope.LeaseExpiresAt) ?? DBNull.Value);
        command.Parameters.AddWithValue($"@last_error{suffix}", (object?) envelope.LastError ?? DBNull.Value);
        command.Parameters.AddWithValue($"@correlation_id{suffix}", (object?) envelope.CorrelationId ?? DBNull.Value);
        command.Parameters.AddWithValue($"@causation_id{suffix}", (object?) envelope.CausationId ?? DBNull.Value);
        command.Parameters.AddWithValue(
            $"@tenant_id{suffix}",
            SqliteIdempotencyResolution.NormalizeTenantParameter(envelope.TenantId));
        command.Parameters.AddWithValue($"@idempotency_key{suffix}", (object?) envelope.IdempotencyKey ?? DBNull.Value);
        command.Parameters.AddWithValue(
            $"@trace_context{suffix}",
            string.IsNullOrWhiteSpace(envelope.TraceContext) ? DBNull.Value : envelope.TraceContext);
        command.Parameters.AddWithValue($"@lease_generation{suffix}", envelope.LeaseGeneration);
    }

    private static async Task<OutboxEnvelope?> ReadSingleOrDefaultAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadEnvelope(reader)
            : null;
    }

    private static async Task<IReadOnlyList<OutboxEnvelope>> ReadManyAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var envelopes = new List<OutboxEnvelope>();

        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            envelopes.Add(ReadEnvelope(reader));
        }

        return envelopes;
    }

    private static OutboxEnvelope ReadEnvelope(SqliteDataReader reader)
    {
        return new OutboxEnvelope
        {
            Id = SqliteValueEncoding.ParseGuid(reader.GetString(0)),
            ContractName = reader.GetString(1),
            ContractVersion = reader.GetInt32(2),
            Payload = reader.GetString(3),
            Topic = GetNullableString(reader, 4),
            CreatedAt = SqliteValueEncoding.FromUtcTicks(reader.GetInt64(5)),
            VisibleAfter = GetNullableTimestamp(reader, 6),
            Status = (OutboxStatus) reader.GetInt32(7),
            AttemptCount = reader.GetInt32(8),
            LeaseOwner = GetNullableString(reader, 9),
            LeaseExpiresAt = GetNullableTimestamp(reader, 10),
            LastError = GetNullableString(reader, 11),
            CorrelationId = GetNullableString(reader, 12),
            CausationId = GetNullableString(reader, 13),
            TenantId = GetNullableString(reader, 14),
            IdempotencyKey = GetNullableString(reader, 15),
            TraceContext = GetNullableString(reader, 16),
            PublishedAt = GetNullableTimestamp(reader, 17),
            LeaseGeneration = reader.GetInt64(18),
            LastAttemptedAt = GetNullableTimestamp(reader, 19),
            FirstFailedAt = GetNullableTimestamp(reader, 20),
            DeadLetteredAt = GetNullableTimestamp(reader, 21),
            LastLeaseOwner = GetNullableString(reader, 22),
            ErrorType = GetNullableString(reader, 23),
            Handler = GetNullableString(reader, 24)
        };
    }

    private static OutboxFailureSummary ReadFailureSummary(SqliteDataReader reader)
    {
        return new OutboxFailureSummary
        {
            ContractName = reader.GetString(0),
            ContractVersion = reader.GetInt32(1),
            FailedCount = reader.GetInt32(2),
            DeadLetteredCount = reader.GetInt32(3),
            LastError = GetNullableString(reader, 4),
            LastErrorType = GetNullableString(reader, 5),
            LastFailedAt = GetNullableTimestamp(reader, 6)
        };
    }

    private DateTimeOffset GetUtcNow()
    {
        return _useExplicitClock ? _timeProvider.GetUtcNow() : DateTimeOffset.UtcNow;
    }

    private DateTimeOffset ResolvePublishedAt(OutboxEnvelope envelope)
    {
        return envelope.PublishedAt ?? GetUtcNow();
    }

    private DateTimeOffset ResolveFirstFailedAt(OutboxEnvelope envelope)
    {
        return envelope.FirstFailedAt ?? GetUtcNow();
    }

    private DateTimeOffset ResolveDeadLetteredAt(OutboxEnvelope envelope)
    {
        return envelope.DeadLetteredAt ?? GetUtcNow();
    }

    private static DateTimeOffset? GetNullableTimestamp(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : SqliteValueEncoding.FromUtcTicks(reader.GetInt64(ordinal));
    }

    private static string? GetNullableString(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static void AddFilterParameters(SqliteCommand command, OutboxMessageFilter filter)
    {
        var hasStatusFilter = filter.Statuses is { Count: > 0 };

        var statusesJson = hasStatusFilter
            ? JsonSerializer.Serialize(filter.Statuses!.Select(static status => (int) status))
            : "[]";

        command.Parameters.AddWithValue("@status_filter", hasStatusFilter ? 0 : 1);
        command.Parameters.AddWithValue("@statuses_json", statusesJson);
        command.Parameters.AddWithValue(
            "@message_id",
            filter.MessageId is null ? DBNull.Value : SqliteValueEncoding.FormatGuid(filter.MessageId.Value));
        command.Parameters.AddWithValue(
            "@message_ids_json",
            filter.MessageIds is { Count: > 0 }
                ? JsonSerializer.Serialize(filter.MessageIds.Select(SqliteValueEncoding.FormatGuid))
                : DBNull.Value);
        command.Parameters.AddWithValue("@contract_name", (object?) filter.ContractName ?? DBNull.Value);
        command.Parameters.AddWithValue("@topic", (object?) filter.Topic ?? DBNull.Value);
        command.Parameters.AddWithValue("@correlation_id", (object?) filter.CorrelationId ?? DBNull.Value);
        command.Parameters.AddWithValue("@causation_id", (object?) filter.CausationId ?? DBNull.Value);
        command.Parameters.AddWithValue("@tenant_id", (object?) NormalizeTenantFilter(filter.TenantId) ?? DBNull.Value);
        command.Parameters.AddWithValue("@created_after", (object?) SqliteValueEncoding.ToNullableUtcTicks(filter.CreatedAfter) ?? DBNull.Value);
        command.Parameters.AddWithValue("@created_before", (object?) SqliteValueEncoding.ToNullableUtcTicks(filter.CreatedBefore) ?? DBNull.Value);
    }

    private static void AddCursorParameters(SqliteCommand command, string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            command.Parameters.AddWithValue("@cursor_created_at", DBNull.Value);
            command.Parameters.AddWithValue("@cursor_id", DBNull.Value);
            return;
        }

        if (!OutboxMessagePageCursor.TryDecode(cursor, out var createdAt, out var messageId))
        {
            throw new ArgumentException("The cursor is invalid.", nameof(cursor));
        }

        command.Parameters.AddWithValue("@cursor_created_at", SqliteValueEncoding.ToUtcTicks(createdAt));
        command.Parameters.AddWithValue("@cursor_id", SqliteValueEncoding.FormatGuid(messageId));
    }

    private static OutboxMessagePage BuildPage(IReadOnlyList<OutboxEnvelope> envelopes, int pageSize)
    {
        var hasMore = envelopes.Count > pageSize;
        var items = hasMore ? envelopes.Take(pageSize).ToList() : envelopes;

        var nextCursor = hasMore
            ? OutboxMessagePageCursor.Encode(items[^1].CreatedAt, items[^1].Id)
            : null;

        return new OutboxMessagePage(items, hasMore, nextCursor);
    }

    private static void ValidatePageSize(int pageSize)
    {
        if (pageSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), pageSize, "Page size must be greater than zero.");
        }
    }

    private static string? NormalizeTenantFilter(string? tenantId)
    {
        return tenantId is null ? null : SqliteIdempotencyResolution.NormalizeTenantParameter(tenantId);
    }

    private static SqliteCommand CreateCommand(SqliteConnection connection, SqliteTransaction? transaction)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        return command;
    }

    private static SqliteCommand CreateCommand(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        var command = CreateCommand(connection, transaction);
        command.CommandText = sql;
        return command;
    }

    private Task<T> ExecuteWriteAsync<T>(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        if (_transactionConnection is not null && _transaction is not null)
        {
            return operation(_transactionConnection, _transaction, cancellationToken);
        }

        return _connectionFactory.ExecuteWriteAsync(operation, cancellationToken);
    }

    private Task<T> ExecuteReadAsync<T>(
        Func<SqliteConnection, SqliteTransaction?, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        if (_transactionConnection is not null)
        {
            return operation(_transactionConnection, _transaction, cancellationToken);
        }

        return SqliteRetryExecutor.ExecuteAsync(
            async ct =>
            {
                var lease = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
                await using (lease.ConfigureAwait(false))
                {
                    return await operation(lease.Connection, null, ct).ConfigureAwait(false);
                }
            },
            _connectionFactory.PragmaOptions,
            cancellationToken);
    }
}
