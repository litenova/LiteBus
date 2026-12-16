using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.Sqlite;
using LiteBus.Storage.Sqlite.Stores;
using Microsoft.Data.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     SQLite inbox store backed by raw <see cref="Microsoft.Data.Sqlite" /> commands.
/// </summary>
/// <remarks>
///     <para>
///         The store implements the writer, lease, state, and operations roles against one table because the SQLite
///         transaction boundary is the shared resource. Consumers still depend on the narrow role interfaces so
///         acceptance code, processors, and tests use the smallest required capability.
///     </para>
///     <para>
///         Writes open <c>BEGIN IMMEDIATE</c> transactions through <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" /> when not
///         enlisted in a caller transaction, preventing mid-transaction lock upgrade failures. Expired processing
///         leases become eligible for another worker, providing at-least-once execution after worker failure.
///     </para>
/// </remarks>
public sealed class SqliteInboxStore :
    IInboxStore,
    ITransactionalInboxStore,
    IInboxProcessingStore,
    IInboxOperationsStore
{
    /// <summary>
    ///     The shared SELECT column list used by inbox queries, batch idempotency lookups, and returning clauses.
    /// </summary>
    private const string BatchSelectColumns = """
                                              message_id,
                                              contract_name,
                                              contract_version,
                                              payload,
                                              created_at,
                                              visible_after,
                                              attempt_count,
                                              status,
                                              idempotency_key,
                                              lease_owner,
                                              lease_expires_at,
                                              last_error,
                                              correlation_id,
                                              causation_id,
                                              tenant_id,
                                              trace_context,
                                              completed_at,
                                              lease_generation,
                                              last_attempted_at,
                                              first_failed_at,
                                              dead_lettered_at,
                                              last_lease_owner,
                                              error_type
                                              """;

    /// <summary>
    ///     Limits each multi-row insert statement to 50 rows (850 parameters) so callers can enqueue batches of any
    ///     size without approaching SQLite's parameter limit.
    /// </summary>
    private const int InsertBatchSize = 50;

    /// <summary>
    ///     Limits each cleanup statement so retention and purge work runs in bounded transactions.
    /// </summary>
    private const int DeleteBatchSize = 1000;

    /// <summary>
    ///     The SQLite connection factory used to open connections and <c>BEGIN IMMEDIATE</c> write transactions.
    /// </summary>
    private readonly SqliteConnectionFactory _connectionFactory;

    /// <summary>
    ///     The store table and metadata options.
    /// </summary>
    private readonly SqliteInboxStoreOptions _options;

    /// <summary>
    ///     The quoted inbox table name built from store options at construction time.
    /// </summary>
    private readonly string _tableName;

    /// <summary>
    ///     The existing SQLite connection used when callers provide an external transaction boundary.
    /// </summary>
    private readonly SqliteConnection? _transactionConnection;

    /// <summary>
    ///     The existing SQLite transaction used for command execution when provided by the caller.
    /// </summary>
    private readonly SqliteTransaction? _transaction;

    /// <summary>
    ///     The optional in-process work signal woken when new or requeued work commits outside a caller transaction.
    /// </summary>
    private readonly SqliteInboxWorkSignal? _workSignal;

    /// <summary>
    ///     The clock used when an explicit <see cref="TimeProvider" /> was supplied by the caller.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Whether an explicit <see cref="TimeProvider" /> other than <see cref="TimeProvider.System" /> was supplied.
    /// </summary>
    /// <remarks>
    ///     When <see langword="false" />, lease visibility, lease expiry, and fallback timestamps use
    ///     <see cref="DateTimeOffset.UtcNow" />, preserving the store clock that ignores caller skew. When
    ///     <see langword="true" />, those values come from <see cref="_timeProvider" />.
    /// </remarks>
    private readonly bool _useExplicitClock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxStore" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The store options.</param>
    /// <param name="timeProvider">
    ///     Optional clock for lease visibility, lease expiry, and fallback terminal timestamps; when
    ///     <see langword="null" /> or <see cref="TimeProvider.System" />, the store reads
    ///     <see cref="DateTimeOffset.UtcNow" /> so caller skew stays ignored.
    /// </param>
    public SqliteInboxStore(
        SqliteConnectionFactory connectionFactory,
        SqliteInboxStoreOptions? options = null,
        TimeProvider? timeProvider = null)
        : this(connectionFactory, options, workSignal: null, timeProvider)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxStore" /> class with an optional work signal.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The store options.</param>
    /// <param name="workSignal">The optional work signal woken on direct store writes.</param>
    /// <param name="timeProvider">Optional clock for lease visibility, lease expiry, and fallback terminal timestamps.</param>
    internal SqliteInboxStore(
        SqliteConnectionFactory connectionFactory,
        SqliteInboxStoreOptions? options,
        SqliteInboxWorkSignal? workSignal,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteInboxStoreOptions();

        _connectionFactory = connectionFactory;
        _options = options;
        _tableName = SqliteIdentifier.Quote(options.TableName);
        _workSignal = workSignal;
        _useExplicitClock = timeProvider is not null && !ReferenceEquals(timeProvider, TimeProvider.System);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxStore" /> class bound to an existing transaction.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The store options.</param>
    /// <param name="tableName">The quoted inbox table name.</param>
    /// <param name="transactionConnection">The existing open SQLite connection.</param>
    /// <param name="transaction">The existing SQLite transaction.</param>
    /// <param name="workSignal">The optional work signal.</param>
    /// <param name="timeProvider">The clock carried from the store this bound store was created from.</param>
    private SqliteInboxStore(
        SqliteConnectionFactory connectionFactory,
        SqliteInboxStoreOptions options,
        string tableName,
        SqliteConnection transactionConnection,
        SqliteTransaction transaction,
        SqliteInboxWorkSignal? workSignal,
        TimeProvider? timeProvider)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        ArgumentNullException.ThrowIfNull(transactionConnection);
        ArgumentNullException.ThrowIfNull(transaction);

        _connectionFactory = connectionFactory;
        _options = options;
        _tableName = tableName;
        _transactionConnection = transactionConnection;
        _transaction = transaction;
        _workSignal = workSignal;
        _useExplicitClock = timeProvider is not null && !ReferenceEquals(timeProvider, TimeProvider.System);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    ///     Reads the current UTC instant from the explicit clock, or from <see cref="DateTimeOffset.UtcNow" /> when no
    ///     explicit clock was supplied.
    /// </summary>
    /// <returns>The current UTC timestamp.</returns>
    private DateTimeOffset GetUtcNow()
    {
        return _useExplicitClock ? _timeProvider.GetUtcNow() : DateTimeOffset.UtcNow;
    }

    /// <inheritdoc />
    public async Task<RequeueResult> RequeueAsync(IReadOnlyList<Guid> messageIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);

        if (messageIds.Count == 0)
        {
            return new RequeueResult(0, 0);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var requeued = await ExecuteWriteAsync(
                async (connection, transaction, ct) =>
                {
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

                        using var singleCommand = CreateCommand(connection, transaction, singleSql);
                        singleCommand.Parameters.AddWithValue("@pending_status", (int) InboxStatus.Pending);
                        singleCommand.Parameters.AddWithValue("@dead_lettered_status", (int) InboxStatus.DeadLettered);
                        singleCommand.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(messageIds[0]));
                        return await singleCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    var messageIdsJson = JsonSerializer.Serialize(
                        messageIds.Select(SqliteValueEncoding.FormatGuid));

                    var batchSql = $"""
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

                    using var batchCommand = CreateCommand(connection, transaction, batchSql);
                    batchCommand.Parameters.AddWithValue("@pending_status", (int) InboxStatus.Pending);
                    batchCommand.Parameters.AddWithValue("@dead_lettered_status", (int) InboxStatus.DeadLettered);
                    batchCommand.Parameters.AddWithValue("@message_ids_json", messageIdsJson);
                    return await batchCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (requeued > 0 && _transaction is null)
        {
            _workSignal?.Signal();
        }

        return new RequeueResult(messageIds.Count, requeued);
    }

    /// <inheritdoc />
    public async Task<int> DeleteCompletedOlderThanAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var olderThanTicks = SqliteValueEncoding.ToUtcTicks(olderThan);
        var deletedTotal = 0;

        while (true)
        {
            var deleted = await ExecuteWriteAsync(
                    async (connection, transaction, ct) =>
                    {
                        var sql = $"""
                                   DELETE FROM {_tableName}
                                   WHERE rowid IN
                                   (
                                       SELECT rowid
                                       FROM {_tableName}
                                       WHERE status = @completed_status
                                           AND COALESCE(completed_at, created_at) < @older_than
                                       LIMIT @batch_size
                                   );
                                   """;

                        using var command = CreateCommand(connection, transaction, sql);
                        command.Parameters.AddWithValue("@completed_status", (int) InboxStatus.Completed);
                        command.Parameters.AddWithValue("@older_than", olderThanTicks);
                        command.Parameters.AddWithValue("@batch_size", DeleteBatchSize);
                        return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            deletedTotal += deleted;

            if (deleted < DeleteBatchSize)
            {
                return deletedTotal;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<InboxStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await ExecuteReadAsync(
                async (connection, transaction, ct) =>
                {
                    var sql = $"""
                               SELECT status, COUNT(*)
                               FROM {_tableName}
                               GROUP BY status;
                               """;

                    using var command = CreateCommand(connection, transaction, sql);
                    using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    var counts = new Dictionary<InboxStatus, int>();

                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        counts[(InboxStatus) reader.GetInt32(0)] = reader.GetInt32(1);
                    }

                    return (IReadOnlyDictionary<InboxStatus, int>) counts;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<StoreSchemaInfo> GetSchemaInfoAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var recordedVersion = await ExecuteReadAsync(
                async (connection, transaction, ct) =>
                {
                    var context = SqliteSchemaOperationContext.ForVersionLookup(
                        connection,
                        transaction,
                        _options,
                        SqliteSchemaComponents.Inbox,
                        SqliteTableReference.ForStore(_options),
                        _options.Logger ?? NullSqliteSchemaLogger.Instance);

                    return await SqliteSchemaVersionStore.GetVersionAsync(context, ct).ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);

        var recorded = recordedVersion == 0
            ? SqliteInboxSchema.CurrentSchemaVersion
            : recordedVersion;

        return new StoreSchemaInfo(
            SqliteSchemaComponents.Inbox,
            SqliteInboxSchema.CurrentSchemaVersion,
            recorded,
            SchemaName: null,
            TableName: _options.TableName);
    }

    /// <inheritdoc />
    public async Task<InboxMessagePage> QueryAsync(
        InboxMessageFilter filter,
        InboxMessagePageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);
        ValidatePageSize(pageRequest.PageSize);
        cancellationToken.ThrowIfCancellationRequested();

        return await ExecuteReadAsync(
                async (connection, transaction, ct) =>
                {
                    var sql = $"""
                               SELECT
                                   {BatchSelectColumns}
                               FROM {_tableName}
                               WHERE (@status_filter = 1 OR status IN (SELECT value FROM json_each(@statuses_json)))
                                   AND (@message_id IS NULL OR message_id = @message_id)
                                   AND (@has_message_ids = 0 OR message_id IN (SELECT value FROM json_each(@message_ids_json)))
                                   AND (@contract_name IS NULL OR contract_name = @contract_name)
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

                    using var command = CreateCommand(connection, transaction, sql);
                    AddFilterParameters(command, filter);
                    AddCursorParameters(command, pageRequest.Cursor);
                    command.Parameters.AddWithValue("@page_size", pageRequest.PageSize + 1);

                    var envelopes = await ReadManyAsync(command, ct).ConfigureAwait(false);
                    return BuildPage(envelopes, pageRequest.PageSize);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> PurgeAsync(InboxMessageFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        cancellationToken.ThrowIfCancellationRequested();

        var deletedTotal = 0;

        while (true)
        {
            var deleted = await ExecuteWriteAsync(
                    async (connection, transaction, ct) =>
                    {
                        var sql = $"""
                                   DELETE FROM {_tableName}
                                   WHERE rowid IN
                                   (
                                       SELECT rowid
                                       FROM {_tableName}
                                       WHERE (@status_filter = 1 OR status IN (SELECT value FROM json_each(@statuses_json)))
                                           AND (@message_id IS NULL OR message_id = @message_id)
                                           AND (@has_message_ids = 0 OR message_id IN (SELECT value FROM json_each(@message_ids_json)))
                                           AND (@contract_name IS NULL OR contract_name = @contract_name)
                                           AND (@correlation_id IS NULL OR correlation_id = @correlation_id)
                                           AND (@causation_id IS NULL OR causation_id = @causation_id)
                                           AND (@tenant_id IS NULL OR tenant_id = @tenant_id)
                                           AND (@created_after IS NULL OR created_at >= @created_after)
                                           AND (@created_before IS NULL OR created_at <= @created_before)
                                       LIMIT @batch_size
                                   );
                                   """;

                        using var command = CreateCommand(connection, transaction, sql);
                        AddFilterParameters(command, filter);
                        command.Parameters.AddWithValue("@batch_size", DeleteBatchSize);
                        return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            deletedTotal += deleted;

            if (deleted < DeleteBatchSize)
            {
                return deletedTotal;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InboxEnvelope>> LeasePendingAsync(
        InboxLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.BatchSize, 0);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);
        cancellationToken.ThrowIfCancellationRequested();

        return await ExecuteWriteAsync(
                async (connection, transaction, ct) =>
                {
                    var now = GetUtcNow();
                    var nowTicks = SqliteValueEncoding.ToUtcTicks(now);
                    var leaseExpiresAtTicks = SqliteValueEncoding.ToUtcTicks(now.Add(request.LeaseDuration));
                    var staleLeaseCutoffTicks = SqliteValueEncoding.ToUtcTicks(now.Subtract(request.LeaseDuration));

                    var sql = $"""
                               UPDATE {_tableName}
                               SET
                                   status = @processing_status,
                                   lease_owner = @lease_owner,
                                   lease_expires_at = @lease_expires_at,
                                   lease_generation = lease_generation + 1,
                                   attempt_count = attempt_count + 1,
                                   last_attempted_at = @now,
                                   last_lease_owner = @lease_owner
                               WHERE message_id IN (
                                   SELECT message_id
                                   FROM {_tableName}
                                   WHERE
                                       (@tenant_id IS NULL OR tenant_id = @tenant_id)
                                       AND ((status IN (@pending_status, @failed_status) AND (visible_after IS NULL OR visible_after <= @now))
                                        OR (status = @processing_status AND lease_expires_at IS NOT NULL AND lease_expires_at <= @now)
                                        OR (status = @processing_status AND lease_expires_at IS NULL AND created_at < @stale_lease_cutoff))
                                   ORDER BY created_at ASC
                                   LIMIT @batch_size
                               )
                               RETURNING
                                   {BatchSelectColumns};
                               """;

                    using var command = CreateCommand(connection, transaction, sql);
                    command.Parameters.AddWithValue("@pending_status", (int) InboxStatus.Pending);
                    command.Parameters.AddWithValue("@failed_status", (int) InboxStatus.Failed);
                    command.Parameters.AddWithValue("@processing_status", (int) InboxStatus.Processing);
                    command.Parameters.AddWithValue("@batch_size", request.BatchSize);
                    command.Parameters.AddWithValue("@lease_owner", request.LeaseOwner);
                    command.Parameters.AddWithValue("@now", nowTicks);
                    command.Parameters.AddWithValue("@lease_expires_at", leaseExpiresAtTicks);
                    command.Parameters.AddWithValue("@stale_lease_cutoff", staleLeaseCutoffTicks);
                    AddNullableTextParameter(command, "@tenant_id", NormalizeTenantFilter(request.TenantId));

                    var leased = await ReadManyAsync(command, ct).ConfigureAwait(false);
                    if (leased.Count <= 1)
                    {
                        return leased;
                    }

                    // SQLite RETURNING visits updated rows in storage order; re-order oldest first to match the SELECT.
                    return (IReadOnlyList<InboxEnvelope>) leased
                        .OrderBy(static envelope => envelope.CreatedAt)
                        .ThenBy(static envelope => envelope.Id)
                        .ToList();
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> RenewLeaseAsync(
        LeaseRenewalRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.LeaseDuration, TimeSpan.Zero);
        cancellationToken.ThrowIfCancellationRequested();

        var affected = await ExecuteWriteAsync(
                async (connection, transaction, ct) =>
                {
                    var expiresAtTicks = SqliteValueEncoding.ToUtcTicks(GetUtcNow().Add(request.LeaseDuration));

                    var sql = $"""
                               UPDATE {_tableName}
                               SET lease_expires_at = @lease_expires_at
                               WHERE message_id = @message_id
                                   AND status = @processing_status
                                   AND lease_owner = @lease_owner
                                   AND lease_generation = @lease_generation;
                               """;

                    using var command = CreateCommand(connection, transaction, sql);
                    command.Parameters.AddWithValue("@lease_expires_at", expiresAtTicks);
                    command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(request.MessageId));
                    command.Parameters.AddWithValue("@processing_status", (int) InboxStatus.Processing);
                    command.Parameters.AddWithValue("@lease_owner", request.LeaseOwner);
                    command.Parameters.AddWithValue("@lease_generation", request.LeaseGeneration);

                    return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<bool> ReleaseLeaseAsync(
        LeaseReleaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LeaseOwner);
        cancellationToken.ThrowIfCancellationRequested();

        var affected = await ExecuteWriteAsync(
                async (connection, transaction, ct) =>
                {
                    var sql = $"""
                               UPDATE {_tableName}
                               SET
                                   status = CASE WHEN last_error IS NULL THEN @pending_status ELSE @failed_status END,
                                   lease_owner = NULL,
                                   lease_expires_at = NULL,
                                   attempt_count = MAX(attempt_count - 1, 0)
                               WHERE message_id = @message_id
                                   AND status = @processing_status
                                   AND lease_owner = @lease_owner
                                   AND lease_generation = @lease_generation;
                               """;

                    using var command = CreateCommand(connection, transaction, sql);
                    command.Parameters.AddWithValue("@pending_status", (int) InboxStatus.Pending);
                    command.Parameters.AddWithValue("@failed_status", (int) InboxStatus.Failed);
                    command.Parameters.AddWithValue("@processing_status", (int) InboxStatus.Processing);
                    command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(request.MessageId));
                    command.Parameters.AddWithValue("@lease_owner", request.LeaseOwner);
                    command.Parameters.AddWithValue("@lease_generation", request.LeaseGeneration);

                    return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<PersistResult> PersistAsync(
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        if (envelopes.Count == 0)
        {
            return PersistResult.Empty;
        }

        List<InboxEnvelope>? completed = null;
        List<InboxEnvelope>? failed = null;
        List<InboxEnvelope>? deadLettered = null;

        foreach (var envelope in envelopes)
        {
            switch (envelope.Status)
            {
                case InboxStatus.Completed:
                    (completed ??= []).Add(envelope);
                    break;

                case InboxStatus.Failed:
                    (failed ??= []).Add(envelope);
                    break;

                case InboxStatus.DeadLettered:
                    (deadLettered ??= []).Add(envelope);
                    break;

                default:
                    throw new InvalidOperationException(
                        $"Envelope '{envelope.Id}' has unexpected status '{envelope.Status}' in PersistAsync. " +
                        "Only Completed, Failed, and DeadLettered are valid outcomes.");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        return await ExecuteWriteAsync(
                async (connection, transaction, ct) =>
                {
                    var persistedMessageIds = new HashSet<Guid>();

                    if (completed is not null)
                    {
                        persistedMessageIds.UnionWith(
                            await PersistCompletedAsync(connection, transaction, completed, ct).ConfigureAwait(false));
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
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<InboxAppendResult> AddAsync(InboxEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        cancellationToken.ThrowIfCancellationRequested();

        var result = await ExecuteWriteAsync(
                (connection, transaction, ct) => AddCoreAsync(connection, transaction, envelope, ct),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.Outcome == InboxAcceptOutcome.Accepted && _transaction is null)
        {
            _workSignal?.Signal();
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InboxAppendResult>> AddBatchAsync(
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        if (envelopes.Count == 0)
        {
            return [];
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (envelopes.Any(static envelope =>
                envelope.IdempotencyConflictMode == IdempotencyConflictMode.Strict))
        {
            var strictResult = await ExecuteWriteAsync(
                    async (connection, transaction, ct) =>
                    {
                        var results = new InboxAppendResult[envelopes.Count];
                        var anyAccepted = false;

                        for (var index = 0; index < envelopes.Count; index++)
                        {
                            results[index] = await AddCoreAsync(connection, transaction, envelopes[index], ct)
                                .ConfigureAwait(false);

                            if (results[index].Outcome == InboxAcceptOutcome.Accepted)
                            {
                                anyAccepted = true;
                            }
                        }

                        return (Results: (IReadOnlyList<InboxAppendResult>) results, AnyAccepted: anyAccepted);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (strictResult.AnyAccepted && _transaction is null)
            {
                _workSignal?.Signal();
            }

            return strictResult.Results;
        }

        if (envelopes.Count == 1)
        {
            return [await AddAsync(envelopes[0], cancellationToken).ConfigureAwait(false)];
        }

        var batchResult = await ExecuteWriteAsync(
                (connection, transaction, ct) => AddBatchCoreAsync(connection, transaction, envelopes, ct),
                cancellationToken)
            .ConfigureAwait(false);

        if (batchResult.AnyAccepted && _transaction is null)
        {
            _workSignal?.Signal();
        }

        return batchResult.Results;
    }

    /// <summary>
    ///     Returns a store that executes commands on an existing SQLite connection and transaction.
    /// </summary>
    /// <param name="connection">The existing open connection owned by the caller.</param>
    /// <param name="transaction">The transaction that should contain inbox writes.</param>
    /// <returns>A store instance bound to the supplied connection and transaction.</returns>
    public ITransactionalInboxStore UseExistingConnection(SqliteConnection connection, SqliteTransaction transaction)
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

        return new SqliteInboxStore(_connectionFactory, _options, _tableName, connection, transaction, _workSignal, _timeProvider);
    }

    /// <summary>
    ///     Inserts one envelope or resolves an existing duplicate row on the supplied connection and transaction.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction.</param>
    /// <param name="envelope">The envelope to accept.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>The append result indicating acceptance or duplicate resolution.</returns>
    private async Task<InboxAppendResult> AddCoreAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        InboxEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var sql = $"""
                   INSERT INTO {_tableName} (
                       message_id,
                       contract_name,
                       contract_version,
                       payload,
                       created_at,
                       visible_after,
                       attempt_count,
                       status,
                       idempotency_key,
                       lease_owner,
                       lease_expires_at,
                       last_error,
                       correlation_id,
                       causation_id,
                       tenant_id,
                       trace_context,
                       lease_generation)
                   VALUES (
                       @message_id,
                       @contract_name,
                       @contract_version,
                       @payload,
                       @created_at,
                       @visible_after,
                       @attempt_count,
                       @status,
                       @idempotency_key,
                       @lease_owner,
                       @lease_expires_at,
                       @last_error,
                       @correlation_id,
                       @causation_id,
                       @tenant_id,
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
            return new InboxAppendResult(storedEnvelope, InboxAcceptOutcome.Accepted);
        }

        var existing = await FindExistingAsync(
                connection,
                transaction,
                envelope.Id,
                envelope.TenantId,
                envelope.IdempotencyKey,
                cancellationToken)
            .ConfigureAwait(false);

        ThrowIfCrossTenantMessageIdMatch(envelope, existing);

        if (envelope.IdempotencyConflictMode == IdempotencyConflictMode.Strict &&
            !HasSameSubmission(envelope, existing))
        {
            throw new IdempotencyConflictException(
                $"An inbox message with idempotency key '{envelope.IdempotencyKey}' or message id '{envelope.Id}' already exists.");
        }

        return new InboxAppendResult(existing, InboxAcceptOutcome.AlreadyAccepted);
    }

    /// <summary>
    ///     Inserts a batch of non-strict envelopes in bounded chunks and resolves any duplicate rows.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction.</param>
    /// <param name="envelopes">The envelopes to accept.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>The ordered append results and whether any row was newly inserted.</returns>
    private async Task<(IReadOnlyList<InboxAppendResult> Results, bool AnyAccepted)> AddBatchCoreAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<InboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        List<InboxEnvelope> inserted = [];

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
                    $"@created_at_{index}, @visible_after_{index}, @attempt_count_{index}, @status_{index}, " +
                    $"@idempotency_key_{index}, @lease_owner_{index}, @lease_expires_at_{index}, @last_error_{index}, " +
                    $"@correlation_id_{index}, @causation_id_{index}, @tenant_id_{index}, @trace_context_{index}, " +
                    $"@lease_generation_{index})");
            }

            var sql = $"""
                       INSERT INTO {_tableName} (
                           message_id,
                           contract_name,
                           contract_version,
                           payload,
                           created_at,
                           visible_after,
                           attempt_count,
                           status,
                           idempotency_key,
                           lease_owner,
                           lease_expires_at,
                           last_error,
                           correlation_id,
                           causation_id,
                           tenant_id,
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
        var results = new InboxAppendResult[envelopes.Count];
        var assignedInsertedIds = new HashSet<Guid>();
        List<SqliteBatchIdempotencyLookup.LookupKey> missingKeys = [];

        for (var index = 0; index < envelopes.Count; index++)
        {
            var envelope = envelopes[index];

            if (insertedById.TryGetValue(envelope.Id, out var accepted) &&
                assignedInsertedIds.Add(envelope.Id))
            {
                results[index] = new InboxAppendResult(accepted, InboxAcceptOutcome.Accepted);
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
                            cancellationToken)
                        .ConfigureAwait(false);

                ThrowIfCrossTenantMessageIdMatch(envelope, existing);

                results[index] = new InboxAppendResult(
                    existing,
                    InboxAcceptOutcome.AlreadyAccepted);
            }
        }

        return (results, inserted.Count > 0);
    }

    /// <summary>
    ///     Throws when a message identifier already exists for another tenant.
    /// </summary>
    /// <param name="envelope">The incoming envelope.</param>
    /// <param name="existing">The existing envelope.</param>
    private static void ThrowIfCrossTenantMessageIdMatch(InboxEnvelope envelope, InboxEnvelope existing)
    {
        if (existing.Id == envelope.Id &&
            !string.Equals(
                SqliteIdempotencyResolution.NormalizeTenantParameter(envelope.TenantId),
                SqliteIdempotencyResolution.NormalizeTenantParameter(existing.TenantId),
                StringComparison.Ordinal))
        {
            throw new IdempotencyConflictException(
                $"An inbox message with message id '{envelope.Id}' already exists for another tenant.");
        }
    }

    /// <summary>
    ///     Determines whether a strict replay describes the same inbox submission.
    /// </summary>
    /// <param name="requested">The incoming envelope.</param>
    /// <param name="stored">The existing envelope.</param>
    /// <returns><see langword="true" /> when identity and message content match.</returns>
    private static bool HasSameSubmission(InboxEnvelope requested, InboxEnvelope stored)
    {
        return requested.Id == stored.Id &&
               requested.ContractVersion == stored.ContractVersion &&
               string.Equals(requested.ContractName, stored.ContractName, StringComparison.Ordinal) &&
               string.Equals(requested.Payload, stored.Payload, StringComparison.Ordinal) &&
               string.Equals(requested.IdempotencyKey, stored.IdempotencyKey, StringComparison.Ordinal) &&
               string.Equals(requested.CorrelationId, stored.CorrelationId, StringComparison.Ordinal) &&
               string.Equals(requested.CausationId, stored.CausationId, StringComparison.Ordinal) &&
               string.Equals(
                   SqliteIdempotencyResolution.NormalizeTenantParameter(requested.TenantId),
                   SqliteIdempotencyResolution.NormalizeTenantParameter(stored.TenantId),
                   StringComparison.Ordinal);
    }

    /// <summary>
    ///     Persists completed status for one or more envelopes.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction.</param>
    /// <param name="envelopes">The completed envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>A task that returns the message identifiers updated under the lease guard.</returns>
    private async Task<HashSet<Guid>> PersistCompletedAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        List<InboxEnvelope> envelopes,
        CancellationToken cancellationToken)
    {
        if (envelopes.Count == 1)
        {
            var envelope = envelopes[0];

            var sql = $"""
                       UPDATE {_tableName}
                       SET
                           status = @completed_status,
                           lease_owner = NULL,
                           last_lease_owner = @owner,
                           lease_expires_at = NULL,
                           last_error = NULL,
                           error_type = NULL,
                           completed_at = @completed_at
                       WHERE message_id = @message_id
                           AND status = @in_flight_status
                           AND lease_owner = @owner
                           AND lease_generation = @lease_generation
                       RETURNING message_id;
                       """;

            using var command = CreateCommand(connection, transaction, sql);
            command.Parameters.AddWithValue("@completed_status", (int) InboxStatus.Completed);
            command.Parameters.AddWithValue("@in_flight_status", (int) InboxStatus.Processing);
            command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(envelope.Id));
            command.Parameters.AddWithValue("@owner", envelope.LeaseOwner!);
            command.Parameters.AddWithValue("@lease_generation", envelope.LeaseGeneration);
            command.Parameters.AddWithValue("@completed_at", SqliteValueEncoding.ToUtcTicks(ResolveCompletedAt(envelope)));
            return await ExecuteTerminalUpdateWithReturningAsync(command, cancellationToken).ConfigureAwait(false);
        }

        var batchJson = JsonSerializer.Serialize(envelopes.Select(envelope => new
        {
            message_id = SqliteValueEncoding.FormatGuid(envelope.Id),
            lease_owner = envelope.LeaseOwner!,
            lease_generation = envelope.LeaseGeneration,
            completed_at = SqliteValueEncoding.ToUtcTicks(ResolveCompletedAt(envelope))
        }));

        var batchSql = $"""
                        UPDATE {_tableName}
                        SET
                            status = @completed_status,
                            lease_owner = NULL,
                            last_lease_owner = batch.lease_owner,
                            lease_expires_at = NULL,
                            last_error = NULL,
                            error_type = NULL,
                            completed_at = batch.completed_at
                        FROM (
                            SELECT
                                json_extract(value, '$.message_id') AS message_id,
                                json_extract(value, '$.lease_owner') AS lease_owner,
                                json_extract(value, '$.lease_generation') AS lease_generation,
                                json_extract(value, '$.completed_at') AS completed_at
                            FROM json_each(@batch_json)
                        ) AS batch
                        WHERE {_tableName}.message_id = batch.message_id
                            AND {_tableName}.status = @in_flight_status
                            AND {_tableName}.lease_owner = batch.lease_owner
                            AND {_tableName}.lease_generation = batch.lease_generation
                        RETURNING message_id;
                        """;

        using var batchCommand = CreateCommand(connection, transaction, batchSql);
        batchCommand.Parameters.AddWithValue("@completed_status", (int) InboxStatus.Completed);
        batchCommand.Parameters.AddWithValue("@in_flight_status", (int) InboxStatus.Processing);
        batchCommand.Parameters.AddWithValue("@batch_json", batchJson);
        return await ExecuteTerminalUpdateWithReturningAsync(batchCommand, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Persists failed status and retry metadata for one or more envelopes.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction.</param>
    /// <param name="envelopes">The failed envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>A task that returns the message identifiers updated under the lease guard.</returns>
    private async Task<HashSet<Guid>> PersistFailedAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        List<InboxEnvelope> envelopes,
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
            command.Parameters.AddWithValue("@failed_status", (int) InboxStatus.Failed);
            command.Parameters.AddWithValue("@in_flight_status", (int) InboxStatus.Processing);
            command.Parameters.AddWithValue(
                "@visible_after",
                (object?) SqliteValueEncoding.ToNullableUtcTicks(envelope.VisibleAfter) ?? DBNull.Value);
            command.Parameters.AddWithValue("@last_error", envelope.LastError!);
            command.Parameters.AddWithValue("@error_type", (object?) envelope.ErrorType ?? DBNull.Value);
            command.Parameters.AddWithValue("@first_failed_at", SqliteValueEncoding.ToUtcTicks(ResolveFirstFailedAt(envelope)));
            command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(envelope.Id));
            command.Parameters.AddWithValue("@owner", envelope.LeaseOwner!);
            command.Parameters.AddWithValue("@lease_generation", envelope.LeaseGeneration);
            return await ExecuteTerminalUpdateWithReturningAsync(command, cancellationToken).ConfigureAwait(false);
        }

        var batchJson = JsonSerializer.Serialize(envelopes.Select(envelope => new
        {
            message_id = SqliteValueEncoding.FormatGuid(envelope.Id),
            lease_owner = envelope.LeaseOwner!,
            lease_generation = envelope.LeaseGeneration,
            visible_after = SqliteValueEncoding.ToNullableUtcTicks(envelope.VisibleAfter),
            last_error = envelope.LastError!,
            error_type = envelope.ErrorType,
            first_failed_at = SqliteValueEncoding.ToUtcTicks(ResolveFirstFailedAt(envelope))
        }));

        var batchSql = $"""
                        UPDATE {_tableName}
                        SET
                            status = @failed_status,
                            visible_after = batch.visible_after,
                            lease_owner = NULL,
                            last_lease_owner = batch.lease_owner,
                            lease_expires_at = NULL,
                            last_error = batch.last_error,
                            error_type = batch.error_type,
                            first_failed_at = COALESCE({_tableName}.first_failed_at, batch.first_failed_at)
                        FROM (
                            SELECT
                                json_extract(value, '$.message_id') AS message_id,
                                json_extract(value, '$.lease_owner') AS lease_owner,
                                json_extract(value, '$.lease_generation') AS lease_generation,
                                json_extract(value, '$.visible_after') AS visible_after,
                                json_extract(value, '$.last_error') AS last_error,
                                json_extract(value, '$.error_type') AS error_type,
                                json_extract(value, '$.first_failed_at') AS first_failed_at
                            FROM json_each(@batch_json)
                        ) AS batch
                        WHERE {_tableName}.message_id = batch.message_id
                            AND {_tableName}.status = @in_flight_status
                            AND {_tableName}.lease_owner = batch.lease_owner
                            AND {_tableName}.lease_generation = batch.lease_generation
                        RETURNING message_id;
                        """;

        using var batchCommand = CreateCommand(connection, transaction, batchSql);
        batchCommand.Parameters.AddWithValue("@failed_status", (int) InboxStatus.Failed);
        batchCommand.Parameters.AddWithValue("@in_flight_status", (int) InboxStatus.Processing);
        batchCommand.Parameters.AddWithValue("@batch_json", batchJson);
        return await ExecuteTerminalUpdateWithReturningAsync(batchCommand, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Persists dead-letter status for one or more envelopes.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction.</param>
    /// <param name="envelopes">The dead-lettered envelopes to persist.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>A task that returns the message identifiers updated under the lease guard.</returns>
    private async Task<HashSet<Guid>> PersistDeadLetteredAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        List<InboxEnvelope> envelopes,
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
            command.Parameters.AddWithValue("@dead_lettered_status", (int) InboxStatus.DeadLettered);
            command.Parameters.AddWithValue("@in_flight_status", (int) InboxStatus.Processing);
            command.Parameters.AddWithValue("@last_error", envelope.LastError!);
            command.Parameters.AddWithValue("@error_type", (object?) envelope.ErrorType ?? DBNull.Value);
            command.Parameters.AddWithValue("@first_failed_at", SqliteValueEncoding.ToUtcTicks(ResolveFirstFailedAt(envelope)));
            command.Parameters.AddWithValue("@dead_lettered_at", SqliteValueEncoding.ToUtcTicks(ResolveDeadLetteredAt(envelope)));
            command.Parameters.AddWithValue("@message_id", SqliteValueEncoding.FormatGuid(envelope.Id));
            command.Parameters.AddWithValue("@owner", envelope.LeaseOwner!);
            command.Parameters.AddWithValue("@lease_generation", envelope.LeaseGeneration);
            return await ExecuteTerminalUpdateWithReturningAsync(command, cancellationToken).ConfigureAwait(false);
        }

        var batchJson = JsonSerializer.Serialize(envelopes.Select(envelope => new
        {
            message_id = SqliteValueEncoding.FormatGuid(envelope.Id),
            lease_owner = envelope.LeaseOwner!,
            lease_generation = envelope.LeaseGeneration,
            last_error = envelope.LastError!,
            error_type = envelope.ErrorType,
            first_failed_at = SqliteValueEncoding.ToUtcTicks(ResolveFirstFailedAt(envelope)),
            dead_lettered_at = SqliteValueEncoding.ToUtcTicks(ResolveDeadLetteredAt(envelope))
        }));

        var batchSql = $"""
                        UPDATE {_tableName}
                        SET
                            status = @dead_lettered_status,
                            lease_owner = NULL,
                            last_lease_owner = batch.lease_owner,
                            lease_expires_at = NULL,
                            last_error = batch.last_error,
                            error_type = batch.error_type,
                            first_failed_at = COALESCE({_tableName}.first_failed_at, batch.first_failed_at),
                            dead_lettered_at = batch.dead_lettered_at
                        FROM (
                            SELECT
                                json_extract(value, '$.message_id') AS message_id,
                                json_extract(value, '$.lease_owner') AS lease_owner,
                                json_extract(value, '$.lease_generation') AS lease_generation,
                                json_extract(value, '$.last_error') AS last_error,
                                json_extract(value, '$.error_type') AS error_type,
                                json_extract(value, '$.first_failed_at') AS first_failed_at,
                                json_extract(value, '$.dead_lettered_at') AS dead_lettered_at
                            FROM json_each(@batch_json)
                        ) AS batch
                        WHERE {_tableName}.message_id = batch.message_id
                            AND {_tableName}.status = @in_flight_status
                            AND {_tableName}.lease_owner = batch.lease_owner
                            AND {_tableName}.lease_generation = batch.lease_generation
                        RETURNING message_id;
                        """;

        using var batchCommand = CreateCommand(connection, transaction, batchSql);
        batchCommand.Parameters.AddWithValue("@dead_lettered_status", (int) InboxStatus.DeadLettered);
        batchCommand.Parameters.AddWithValue("@in_flight_status", (int) InboxStatus.Processing);
        batchCommand.Parameters.AddWithValue("@batch_json", batchJson);
        return await ExecuteTerminalUpdateWithReturningAsync(batchCommand, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Resolves the timestamp written to <c>first_failed_at</c> for a failed or dead-lettered envelope.
    /// </summary>
    /// <param name="envelope">The envelope being persisted.</param>
    /// <returns>The UTC timestamp of the first failure.</returns>
    private DateTimeOffset ResolveFirstFailedAt(InboxEnvelope envelope)
    {
        return envelope.FirstFailedAt ?? GetUtcNow();
    }

    /// <summary>
    ///     Resolves the timestamp written to <c>dead_lettered_at</c> for a dead-lettered envelope.
    /// </summary>
    /// <param name="envelope">The envelope being persisted.</param>
    /// <returns>The UTC timestamp at which the envelope gave up.</returns>
    private DateTimeOffset ResolveDeadLetteredAt(InboxEnvelope envelope)
    {
        return envelope.DeadLetteredAt ?? GetUtcNow();
    }

    /// <summary>
    ///     Executes a guarded terminal update and returns the message identifiers that matched the lease guard.
    /// </summary>
    /// <param name="command">The update command with terminal guard parameters already bound.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>The message identifiers updated by the command.</returns>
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

    /// <summary>
    ///     Reads the row that caused an idempotent insert to be skipped.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The active SQLite transaction.</param>
    /// <param name="messageId">The message id from the attempted insert.</param>
    /// <param name="tenantId">The tenant identifier from the attempted insert.</param>
    /// <param name="idempotencyKey">The idempotency key from the attempted insert, when one was supplied.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns>The existing stored envelope that should be returned to the caller.</returns>
    private async Task<InboxEnvelope> FindExistingAsync(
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

        return await ReadSingleOrDefaultAsync(command, cancellationToken).ConfigureAwait(false) ??
               throw new InvalidOperationException("The inbox insert was skipped but the existing message could not be found.");
    }

    /// <summary>
    ///     Executes a write delegate inside the caller transaction when bound, or inside a new <c>BEGIN IMMEDIATE</c>
    ///     transaction managed by <see cref="LiteBus.Storage.Sqlite.SqliteConnectionFactory" />.
    /// </summary>
    /// <typeparam name="T">The result type returned by the write delegate.</typeparam>
    /// <param name="action">The write delegate receiving connection, transaction, and cancellation token.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>The value returned by <paramref name="action" />.</returns>
    private Task<T> ExecuteWriteAsync<T>(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (_transactionConnection is not null && _transaction is not null)
        {
            return action(_transactionConnection, _transaction, cancellationToken);
        }

        return _connectionFactory.ExecuteWriteAsync(action, cancellationToken);
    }

    /// <summary>
    ///     Executes a read delegate against the caller transaction when bound, or against an opened connection lease
    ///     with transient busy retry protection.
    /// </summary>
    /// <typeparam name="T">The result type returned by the read delegate.</typeparam>
    /// <param name="action">The read delegate receiving connection, optional transaction, and cancellation token.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>The value returned by <paramref name="action" />.</returns>
    private async Task<T> ExecuteReadAsync<T>(
        Func<SqliteConnection, SqliteTransaction?, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (_transactionConnection is not null && _transaction is not null)
        {
            return await action(_transactionConnection, _transaction, cancellationToken).ConfigureAwait(false);
        }

        return await SqliteRetryExecutor.ExecuteAsync(
                async ct =>
                {
                    var lease = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
                    await using (lease.ConfigureAwait(false))
                    {
                        return await action(lease.Connection, null, ct).ConfigureAwait(false);
                    }
                },
                _connectionFactory.PragmaOptions,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates a SQLite command bound to the supplied connection, optional transaction, and SQL text.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The optional active SQLite transaction.</param>
    /// <param name="sql">The SQL command text.</param>
    /// <returns>The initialized SQLite command.</returns>
    private static SqliteCommand CreateCommand(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        var command = CreateCommand(connection, transaction);
        command.CommandText = sql;
        return command;
    }

    /// <summary>
    ///     Creates a SQLite command bound to the supplied connection and optional transaction.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The optional active SQLite transaction.</param>
    /// <returns>The initialized SQLite command.</returns>
    private static SqliteCommand CreateCommand(SqliteConnection connection, SqliteTransaction? transaction)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        return command;
    }

    /// <summary>
    ///     Adds envelope values to a SQLite command for a single-row insert.
    /// </summary>
    /// <param name="command">The command that will insert an inbox row.</param>
    /// <param name="envelope">The envelope being inserted.</param>
    private static void AddEnvelopeParameters(SqliteCommand command, InboxEnvelope envelope)
    {
        AddEnvelopeParameters(command, envelope, null);
    }

    /// <summary>
    ///     Adds envelope values to a SQLite command for a single-row or batched insert.
    /// </summary>
    /// <param name="command">The command that will insert one or more inbox rows.</param>
    /// <param name="envelope">The envelope being inserted.</param>
    /// <param name="parameterSuffix">
    ///     The optional batch index appended to parameter names; pass <see langword="null" /> for single-row inserts.
    /// </param>
    private static void AddEnvelopeParameters(SqliteCommand command, InboxEnvelope envelope, int? parameterSuffix)
    {
        var suffix = parameterSuffix is null ? string.Empty : $"_{parameterSuffix}";

        command.Parameters.AddWithValue($"@message_id{suffix}", SqliteValueEncoding.FormatGuid(envelope.Id));
        command.Parameters.AddWithValue($"@contract_name{suffix}", envelope.ContractName);
        command.Parameters.AddWithValue($"@contract_version{suffix}", envelope.ContractVersion);
        command.Parameters.AddWithValue($"@payload{suffix}", envelope.Payload);
        command.Parameters.AddWithValue($"@created_at{suffix}", SqliteValueEncoding.ToUtcTicks(envelope.CreatedAt));
        command.Parameters.AddWithValue(
            $"@visible_after{suffix}",
            (object?) SqliteValueEncoding.ToNullableUtcTicks(envelope.VisibleAfter) ?? DBNull.Value);
        command.Parameters.AddWithValue($"@attempt_count{suffix}", envelope.AttemptCount);
        command.Parameters.AddWithValue($"@status{suffix}", (int) envelope.Status);
        command.Parameters.AddWithValue($"@idempotency_key{suffix}", (object?) envelope.IdempotencyKey ?? DBNull.Value);
        command.Parameters.AddWithValue($"@lease_owner{suffix}", (object?) envelope.LeaseOwner ?? DBNull.Value);
        command.Parameters.AddWithValue(
            $"@lease_expires_at{suffix}",
            (object?) SqliteValueEncoding.ToNullableUtcTicks(envelope.LeaseExpiresAt) ?? DBNull.Value);
        command.Parameters.AddWithValue($"@last_error{suffix}", (object?) envelope.LastError ?? DBNull.Value);
        command.Parameters.AddWithValue($"@correlation_id{suffix}", (object?) envelope.CorrelationId ?? DBNull.Value);
        command.Parameters.AddWithValue($"@causation_id{suffix}", (object?) envelope.CausationId ?? DBNull.Value);
        command.Parameters.AddWithValue(
            $"@tenant_id{suffix}",
            SqliteIdempotencyResolution.NormalizeTenantParameter(envelope.TenantId));
        command.Parameters.AddWithValue(
            $"@trace_context{suffix}",
            string.IsNullOrWhiteSpace(envelope.TraceContext) ? DBNull.Value : envelope.TraceContext);
        command.Parameters.AddWithValue($"@lease_generation{suffix}", envelope.LeaseGeneration);
    }

    /// <summary>
    ///     Executes a command that returns zero or one inbox envelope.
    /// </summary>
    /// <param name="command">The query command.</param>
    /// <param name="cancellationToken">A token used to cancel reader execution.</param>
    /// <returns>The envelope when a row is returned; otherwise, <see langword="null" />.</returns>
    private static async Task<InboxEnvelope?> ReadSingleOrDefaultAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadEnvelope(reader)
            : null;
    }

    /// <summary>
    ///     Executes a command that returns a batch of inbox envelopes.
    /// </summary>
    /// <param name="command">The query command.</param>
    /// <param name="cancellationToken">A token used to cancel reader execution.</param>
    /// <returns>The envelopes returned by the database in reader order.</returns>
    private static async Task<IReadOnlyList<InboxEnvelope>> ReadManyAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        List<InboxEnvelope> envelopes = [];

        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            envelopes.Add(ReadEnvelope(reader));
        }

        return envelopes;
    }

    /// <summary>
    ///     Maps the current data-reader row to an inbox envelope.
    /// </summary>
    /// <param name="reader">The reader positioned on an inbox row.</param>
    /// <returns>The mapped envelope.</returns>
    private static InboxEnvelope ReadEnvelope(SqliteDataReader reader)
    {
        return new InboxEnvelope
        {
            Id = SqliteValueEncoding.ParseGuid(reader.GetString(0)),
            ContractName = reader.GetString(1),
            ContractVersion = reader.GetInt32(2),
            Payload = reader.GetString(3),
            CreatedAt = SqliteValueEncoding.FromUtcTicks(reader.GetInt64(4)),
            VisibleAfter = GetNullableUtcDateTimeOffset(reader, 5),
            AttemptCount = reader.GetInt32(6),
            Status = (InboxStatus) reader.GetInt32(7),
            IdempotencyKey = GetNullableString(reader, 8),
            LeaseOwner = GetNullableString(reader, 9),
            LeaseExpiresAt = GetNullableUtcDateTimeOffset(reader, 10),
            LastError = GetNullableString(reader, 11),
            CorrelationId = GetNullableString(reader, 12),
            CausationId = GetNullableString(reader, 13),
            TenantId = GetNullableString(reader, 14),
            TraceContext = NormalizeJsonText(GetNullableString(reader, 15)),
            CompletedAt = GetNullableUtcDateTimeOffset(reader, 16),
            LeaseGeneration = reader.GetInt64(17),
            LastAttemptedAt = GetNullableUtcDateTimeOffset(reader, 18),
            FirstFailedAt = GetNullableUtcDateTimeOffset(reader, 19),
            DeadLetteredAt = GetNullableUtcDateTimeOffset(reader, 20),
            LastLeaseOwner = GetNullableString(reader, 21),
            ErrorType = GetNullableString(reader, 22)
        };
    }

    /// <summary>
    ///     Normalizes JSON text read from <c>trace_context</c> columns to a compact round-trip form.
    /// </summary>
    /// <param name="json">The JSON text returned by SQLite.</param>
    /// <returns>The normalized JSON text, or <see langword="null" /> when the input is empty.</returns>
    private static string? NormalizeJsonText(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        using var document = JsonDocument.Parse(json);
        return JsonSerializer.Serialize(document.RootElement);
    }

    /// <summary>
    ///     Resolves the completed timestamp stored for a terminal persist operation.
    /// </summary>
    /// <param name="envelope">The completed envelope being persisted.</param>
    /// <returns>The UTC timestamp written to <c>completed_at</c>.</returns>
    private DateTimeOffset ResolveCompletedAt(InboxEnvelope envelope)
    {
        return envelope.CompletedAt ?? GetUtcNow();
    }

    /// <summary>
    ///     Reads a nullable UTC timestamp stored as integer ticks from the current row.
    /// </summary>
    /// <param name="reader">The reader positioned on a row.</param>
    /// <param name="ordinal">The column ordinal.</param>
    /// <returns>The decoded timestamp when the column is not database null; otherwise, <see langword="null" />.</returns>
    private static DateTimeOffset? GetNullableUtcDateTimeOffset(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal)
            ? null
            : SqliteValueEncoding.FromUtcTicks(reader.GetInt64(ordinal));
    }

    /// <summary>
    ///     Reads a nullable string from the current row.
    /// </summary>
    /// <param name="reader">The reader positioned on a row.</param>
    /// <param name="ordinal">The column ordinal.</param>
    /// <returns>The string when the column is not database null; otherwise, <see langword="null" />.</returns>
    private static string? GetNullableString(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    /// <summary>
    ///     Adds shared filter parameters to a SQLite command.
    /// </summary>
    /// <param name="command">The command receiving filter parameters.</param>
    /// <param name="filter">The optional predicates applied to stored rows.</param>
    private static void AddFilterParameters(SqliteCommand command, InboxMessageFilter filter)
    {
        var hasStatusFilter = filter.Statuses is { Count: > 0 };
        var statusesJson = hasStatusFilter
            ? JsonSerializer.Serialize(filter.Statuses!.Select(static status => (int) status))
            : "[]";

        command.Parameters.AddWithValue("@status_filter", hasStatusFilter ? 0 : 1);
        command.Parameters.AddWithValue("@statuses_json", statusesJson);

        AddNullableTextParameter(
            command,
            "@message_id",
            SqliteValueEncoding.FormatNullableGuid(filter.MessageId));

        var hasMessageIds = filter.MessageIds is { Count: > 0 };
        var messageIdsJson = hasMessageIds
            ? JsonSerializer.Serialize(filter.MessageIds!.Select(SqliteValueEncoding.FormatGuid))
            : "[]";

        command.Parameters.AddWithValue("@has_message_ids", hasMessageIds ? 1 : 0);
        command.Parameters.AddWithValue("@message_ids_json", messageIdsJson);

        AddNullableTextParameter(command, "@contract_name", filter.ContractName);
        AddNullableTextParameter(command, "@correlation_id", filter.CorrelationId);
        AddNullableTextParameter(command, "@causation_id", filter.CausationId);
        AddNullableTextParameter(command, "@tenant_id", NormalizeTenantFilter(filter.TenantId));
        AddNullableTicksParameter(command, "@created_after", filter.CreatedAfter);
        AddNullableTicksParameter(command, "@created_before", filter.CreatedBefore);
    }

    /// <summary>
    ///     Adds keyset cursor parameters to a SQLite command.
    /// </summary>
    /// <param name="command">The command receiving cursor parameters.</param>
    /// <param name="cursor">The opaque cursor from a previous page.</param>
    private static void AddCursorParameters(SqliteCommand command, string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            AddNullableTicksParameter(command, "@cursor_created_at", null);
            AddNullableTextParameter(command, "@cursor_id", null);
            return;
        }

        if (!InboxMessagePageCursor.TryDecode(cursor, out var createdAt, out var messageId))
        {
            throw new ArgumentException("The cursor is invalid.", nameof(cursor));
        }

        AddNullableTicksParameter(command, "@cursor_created_at", createdAt);
        AddNullableTextParameter(command, "@cursor_id", SqliteValueEncoding.FormatGuid(messageId));
    }

    /// <summary>
    ///     Builds a page result from one over-fetched query batch.
    /// </summary>
    /// <param name="envelopes">The ordered envelopes including one optional lookahead row.</param>
    /// <param name="pageSize">The requested page size.</param>
    /// <returns>The page returned to callers.</returns>
    private static InboxMessagePage BuildPage(IReadOnlyList<InboxEnvelope> envelopes, int pageSize)
    {
        var hasMore = envelopes.Count > pageSize;
        var items = hasMore ? envelopes.Take(pageSize).ToList() : envelopes;

        var nextCursor = hasMore
            ? InboxMessagePageCursor.Encode(items[^1].CreatedAt, items[^1].Id)
            : null;

        return new InboxMessagePage(items, hasMore, nextCursor);
    }

    /// <summary>
    ///     Validates that the requested page size is within the supported range.
    /// </summary>
    /// <param name="pageSize">The requested page size.</param>
    private static void ValidatePageSize(int pageSize)
    {
        if (pageSize <= 0 || pageSize > InboxMessagePageRequest.MaxPageSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pageSize),
                pageSize,
                $"Page size must be between 1 and {InboxMessagePageRequest.MaxPageSize}.");
        }
    }

    /// <summary>
    ///     Normalizes a tenant filter value so blank tenants match unscoped rows while a null filter stays unrestricted.
    /// </summary>
    /// <param name="tenantId">The tenant filter supplied by the caller.</param>
    /// <returns><see langword="null" /> when unrestricted; otherwise the normalized tenant identifier.</returns>
    private static string? NormalizeTenantFilter(string? tenantId)
    {
        return tenantId is null ? null : SqliteIdempotencyResolution.NormalizeTenantParameter(tenantId);
    }

    /// <summary>
    ///     Adds a nullable text parameter to a SQLite command.
    /// </summary>
    /// <param name="command">The command receiving the parameter.</param>
    /// <param name="name">The parameter name.</param>
    /// <param name="value">The optional text value.</param>
    private static void AddNullableTextParameter(SqliteCommand command, string name, string? value)
    {
        command.Parameters.AddWithValue(name, (object?) value ?? DBNull.Value);
    }

    /// <summary>
    ///     Adds a nullable UTC ticks parameter to a SQLite command.
    /// </summary>
    /// <param name="command">The command receiving the parameter.</param>
    /// <param name="name">The parameter name.</param>
    /// <param name="value">The optional timestamp value.</param>
    private static void AddNullableTicksParameter(SqliteCommand command, string name, DateTimeOffset? value)
    {
        command.Parameters.AddWithValue(
            name,
            (object?) SqliteValueEncoding.ToNullableUtcTicks(value) ?? DBNull.Value);
    }
}
