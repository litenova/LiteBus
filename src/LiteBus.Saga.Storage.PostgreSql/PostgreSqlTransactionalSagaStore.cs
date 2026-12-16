using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     Scoped PostgreSQL saga store that writes onto the active <see cref="IPostgreSqlTransactionProvider" />
///     transaction, so saga mutations commit atomically with outbox and inbox rows in the same unit of work.
/// </summary>
public sealed class PostgreSqlTransactionalSagaStore : ISagaStore
{
    /// <summary>
    ///     The clock used to stamp saga row creation and update times.
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    ///     The singleton saga store used for reads without an ambient transaction and for writes when immediate
    ///     commit fallback is enabled.
    /// </summary>
    private readonly PostgreSqlSagaStore? _fallbackStore;

    /// <summary>
    ///     The serializer used to convert saga state objects to JSON.
    /// </summary>
    private readonly IMessageSerializer _serializer;

    /// <summary>
    ///     The quoted qualified saga table name built from store options at construction time.
    /// </summary>
    private readonly string _tableName;

    /// <summary>
    ///     The optional ambient PostgreSQL transaction provider supplied by the current scope.
    /// </summary>
    private readonly IPostgreSqlTransactionProvider? _transactionProvider;

    /// <summary>
    ///     Controls behavior when no ambient PostgreSQL transaction is active.
    /// </summary>
    private readonly TransactionalWriteMode _writeMode;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlTransactionalSagaStore" /> class.
    /// </summary>
    /// <param name="dataSource">
    ///     The PostgreSQL data source used for immediate-commit fallback, or <see langword="null" /> when
    ///     <see cref="TransactionalWriteMode.RequireActiveTransaction" /> is configured.
    /// </param>
    /// <param name="transactionProvider">The optional ambient PostgreSQL transaction provider for the current scope.</param>
    /// <param name="serializer">The serializer used to convert saga state objects to JSON.</param>
    /// <param name="options">The optional saga store options.</param>
    /// <param name="writeMode">Controls behavior when no ambient PostgreSQL transaction is active.</param>
    /// <param name="clock">The optional clock used to stamp saga row creation and update times.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dataSource" /> is <see langword="null" /> when
    ///     <paramref name="writeMode" /> is <see cref="TransactionalWriteMode.AllowImmediateCommit" />.
    /// </exception>
    public PostgreSqlTransactionalSagaStore(
        NpgsqlDataSource? dataSource,
        IPostgreSqlTransactionProvider? transactionProvider,
        IMessageSerializer serializer,
        PostgreSqlSagaStoreOptions? options = null,
        TransactionalWriteMode writeMode = TransactionalWriteMode.RequireActiveTransaction,
        TimeProvider? clock = null)
    {
        if (writeMode == TransactionalWriteMode.AllowImmediateCommit)
        {
            ArgumentNullException.ThrowIfNull(dataSource);
        }

        ArgumentNullException.ThrowIfNull(serializer);

        options ??= new PostgreSqlSagaStoreOptions();
        _transactionProvider = transactionProvider;
        _serializer = serializer;
        _tableName = PostgreSqlIdentifier.Qualify(options.SchemaName, options.TableName);
        _clock = clock ?? TimeProvider.System;
        _writeMode = writeMode;
        _fallbackStore = dataSource is null
            ? null
            : new PostgreSqlSagaStore(dataSource, serializer, options, _clock);
    }

    /// <inheritdoc />
    public async Task<SagaInstance<TState>?> LoadAsync<TState>(
        SagaCorrelation correlation,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(correlation);

        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            var snapshot = await PostgreSqlSagaStore.LoadCoreAsync(
                    connection,
                    transaction,
                    _tableName,
                    correlation,
                    cancellationToken)
                .ConfigureAwait(false);

            if (snapshot is null)
            {
                return null;
            }

            var state = await _serializer.DeserializeAsync(typeof(TState), snapshot.StateJson, cancellationToken)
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

        return await RequireFallbackStoreForRead().LoadAsync<TState>(correlation, cancellationToken).ConfigureAwait(false);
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

        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            var stateJson = await _serializer.SerializeAsync(item.State, cancellationToken).ConfigureAwait(false);
            await PostgreSqlSagaStore.SaveCoreAsync(
                    connection,
                    transaction,
                    _tableName,
                    stateJson,
                    _clock.GetUtcNow(),
                    item,
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await RequireFallbackStoreForWrite().SaveAsync(item, cancellationToken).ConfigureAwait(false);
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

        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            var stateJson = await _serializer.SerializeAsync(item.State, cancellationToken).ConfigureAwait(false);
            await PostgreSqlSagaStore.SaveAndCompleteCoreAsync(
                    connection,
                    transaction,
                    _tableName,
                    stateJson,
                    _clock.GetUtcNow(),
                    item,
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await RequireFallbackStoreForWrite().SaveAndCompleteAsync(item, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task CompleteAsync(SagaCompleteItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentOutOfRangeException.ThrowIfNegative(item.ExpectedVersion);

        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            await PostgreSqlSagaStore.CompleteCoreAsync(
                    connection,
                    transaction,
                    _tableName,
                    _clock.GetUtcNow(),
                    item,
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await RequireFallbackStoreForWrite().CompleteAsync(item, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SagaInstanceSummary>> QueryAsync(
        SagaQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(filter.Take, 0);

        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            return await PostgreSqlSagaStore.QueryCoreAsync(connection, transaction, _tableName, filter, cancellationToken)
                .ConfigureAwait(false);
        }

        return await RequireFallbackStoreForRead().QueryAsync(filter, cancellationToken).ConfigureAwait(false);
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

        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            return await PostgreSqlSagaStore.PurgeCoreAsync(connection, transaction, _tableName, filter, cancellationToken)
                .ConfigureAwait(false);
        }

        return await RequireFallbackStoreForWrite().PurgeAsync(filter, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Resolves the fallback singleton store used for a read when no ambient transaction is active.
    /// </summary>
    /// <returns>The fallback saga store.</returns>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when no data source was supplied, so neither an ambient transaction nor the fallback store can
    ///     serve the read.
    /// </exception>
    private PostgreSqlSagaStore RequireFallbackStoreForRead()
    {
        if (_fallbackStore is not null)
        {
            return _fallbackStore;
        }

        throw new InvalidOperationException(
            "Saga reads require an active PostgreSQL transaction or a PostgreSQL data source. " +
            "Activate IPostgreSqlTransactionProvider in the current scope (for example by opening BeginTransactionAsync " +
            "in unit-of-work middleware) or supply a data source when composing PostgreSqlTransactionalSagaStore.");
    }

    /// <summary>
    ///     Resolves the fallback singleton store used for a write when no ambient transaction is active.
    /// </summary>
    /// <returns>The fallback saga store.</returns>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when <see cref="TransactionalWriteMode.RequireActiveTransaction" /> is configured and no ambient
    ///     transaction is active.
    /// </exception>
    private PostgreSqlSagaStore RequireFallbackStoreForWrite()
    {
        if (_writeMode == TransactionalWriteMode.AllowImmediateCommit && _fallbackStore is not null)
        {
            return _fallbackStore;
        }

        throw new InvalidOperationException(
            "Saga writes require an active PostgreSQL transaction. " +
            "Activate IPostgreSqlTransactionProvider in the current scope (for example by opening BeginTransactionAsync " +
            "in unit-of-work middleware) or register AllowImmediateCommit only for development and tests.");
    }
}
