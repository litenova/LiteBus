using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Scoped SQLite saga store that writes onto the active <see cref="ISqliteTransactionProvider" /> transaction, so
///     saga mutations commit atomically with outbox and inbox rows in the same unit of work.
/// </summary>
public sealed class SqliteTransactionalSagaStore : ISagaStore
{
    /// <summary>
    ///     The clock used to stamp saga row creation and update times.
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    ///     The singleton saga store used for reads without an ambient transaction and for writes when immediate
    ///     commit fallback is enabled.
    /// </summary>
    private readonly SqliteSagaStore? _fallbackStore;

    /// <summary>
    ///     The serializer used to convert saga state objects to JSON.
    /// </summary>
    private readonly IMessageSerializer _serializer;

    /// <summary>
    ///     The quoted saga table name built from store options at construction time.
    /// </summary>
    private readonly string _tableName;

    /// <summary>
    ///     The optional ambient SQLite transaction provider supplied by the current scope.
    /// </summary>
    private readonly ISqliteTransactionProvider? _transactionProvider;

    /// <summary>
    ///     Controls behavior when no ambient SQLite transaction is active.
    /// </summary>
    private readonly SqliteTransactionalWriteMode _writeMode;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteTransactionalSagaStore" /> class.
    /// </summary>
    /// <param name="connectionFactory">
    ///     The SQLite connection factory used for immediate-commit fallback, or <see langword="null" /> when
    ///     <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" /> is configured.
    /// </param>
    /// <param name="transactionProvider">The optional ambient SQLite transaction provider for the current scope.</param>
    /// <param name="serializer">The serializer used to convert saga state objects to JSON.</param>
    /// <param name="options">The optional saga store options.</param>
    /// <param name="writeMode">Controls behavior when no ambient SQLite transaction is active.</param>
    /// <param name="clock">The optional clock used to stamp saga row creation and update times.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connectionFactory" /> is <see langword="null" /> when
    ///     <paramref name="writeMode" /> is <see cref="SqliteTransactionalWriteMode.AllowImmediateCommit" />.
    /// </exception>
    public SqliteTransactionalSagaStore(
        SqliteConnectionFactory? connectionFactory,
        ISqliteTransactionProvider? transactionProvider,
        IMessageSerializer serializer,
        SqliteSagaStoreOptions? options = null,
        SqliteTransactionalWriteMode writeMode = SqliteTransactionalWriteMode.RequireActiveTransaction,
        TimeProvider? clock = null)
    {
        if (writeMode == SqliteTransactionalWriteMode.AllowImmediateCommit)
        {
            ArgumentNullException.ThrowIfNull(connectionFactory);
        }

        ArgumentNullException.ThrowIfNull(serializer);

        options ??= new SqliteSagaStoreOptions();
        _transactionProvider = transactionProvider;
        _serializer = serializer;
        _tableName = SqliteIdentifier.Quote(options.TableName);
        _clock = clock ?? TimeProvider.System;
        _writeMode = writeMode;
        _fallbackStore = connectionFactory is null
            ? null
            : new SqliteSagaStore(connectionFactory, serializer, options, _clock);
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
            var snapshot = await SqliteSagaStore.LoadCoreAsync(connection, transaction, _tableName, correlation, cancellationToken)
                .ConfigureAwait(false);

            if (snapshot is null)
            {
                return null;
            }

            return await SqliteSagaStore.MapInstanceAsync<TState>(_serializer, snapshot, correlation, cancellationToken)
                .ConfigureAwait(false);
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
            await SqliteSagaStore.SaveCoreAsync(
                    connection,
                    transaction,
                    _tableName,
                    stateJson,
                    _clock.GetUtcNow(),
                    item,
                    cancellationToken: cancellationToken)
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
            await SqliteSagaStore.SaveAndCompleteCoreAsync(
                    connection,
                    transaction,
                    _tableName,
                    stateJson,
                    _clock.GetUtcNow(),
                    item,
                    cancellationToken: cancellationToken)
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
            await SqliteSagaStore.CompleteCoreAsync(
                    connection,
                    transaction,
                    _tableName,
                    _clock.GetUtcNow(),
                    item,
                    cancellationToken: cancellationToken)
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
            return await SqliteSagaStore.QueryCoreAsync(connection, transaction, _tableName, filter, cancellationToken)
                .ConfigureAwait(false);
        }

        return await RequireFallbackStoreForRead().QueryAsync(filter, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> PurgeAsync(SagaPurgeFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        SqliteSagaStore.ValidatePurgeFilter(filter);

        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            return await SqliteSagaStore.PurgeCoreAsync(
                    connection,
                    transaction,
                    _tableName,
                    filter,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return await RequireFallbackStoreForWrite().PurgeAsync(filter, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Resolves the fallback singleton store used for a read when no ambient transaction is active.
    /// </summary>
    /// <returns>The fallback saga store.</returns>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when no connection factory was supplied, so neither an ambient transaction nor the fallback store
    ///     can serve the read.
    /// </exception>
    private SqliteSagaStore RequireFallbackStoreForRead()
    {
        if (_fallbackStore is not null)
        {
            return _fallbackStore;
        }

        throw new InvalidOperationException(
            "Saga reads require an active SQLite transaction or a SQLite connection factory. " +
            "Activate ISqliteTransactionProvider in the current scope (for example by registering SqliteUnitOfWork " +
            "or opening BEGIN IMMEDIATE in unit-of-work middleware) or supply a connection factory when composing " +
            "SqliteTransactionalSagaStore.");
    }

    /// <summary>
    ///     Resolves the fallback singleton store used for a write when no ambient transaction is active.
    /// </summary>
    /// <returns>The fallback saga store.</returns>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" /> is configured and no ambient
    ///     transaction is active.
    /// </exception>
    private SqliteSagaStore RequireFallbackStoreForWrite()
    {
        if (_writeMode == SqliteTransactionalWriteMode.AllowImmediateCommit && _fallbackStore is not null)
        {
            return _fallbackStore;
        }

        throw new InvalidOperationException(
            "Saga writes require an active SQLite transaction. " +
            "Activate ISqliteTransactionProvider in the current scope (for example by registering SqliteUnitOfWork " +
            "or opening BEGIN IMMEDIATE in unit-of-work middleware) or register AllowImmediateCommit only for " +
            "development and tests.");
    }
}
