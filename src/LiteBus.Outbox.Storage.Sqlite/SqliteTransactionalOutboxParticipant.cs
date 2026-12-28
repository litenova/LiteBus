using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Outbox.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Resolves a bound <see cref="ITransactionalOutboxStore" /> from the ambient SQLite transaction provider and
///     implements <see cref="ITransactionalOutbox" /> against the active scope.
/// </summary>
public sealed class SqliteTransactionalOutboxParticipant : ITransactionalOutbox
{
    private readonly SqliteOutboxStoreRegistration _registration;

    private readonly IOutboxStore _singletonStore;

    private readonly ISqliteTransactionProvider? _transactionProvider;

    private readonly SqliteTransactionalWriteMode _writeMode;

    private readonly IOutboxEnvelopeFactory? _envelopeFactory;

    /// <summary>
    ///     Creates a participant that enqueues through the ambient transaction or the singleton store.
    /// </summary>
    /// <param name="registration">Connection factory and options used to create transactional stores.</param>
    /// <param name="singletonStore">Store used when no ambient transaction is active and fallback commits are allowed.</param>
    /// <param name="transactionProvider">Ambient transaction source for the current scope. <see langword="null" /> means no ambient lookup.</param>
    /// <param name="writeMode">Behavior when no ambient transaction is active.</param>
    /// <param name="envelopeFactory">Factory that builds envelopes for direct enqueue calls.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> or <paramref name="singletonStore" /> is <see langword="null" />.</exception>
    public SqliteTransactionalOutboxParticipant(
        SqliteOutboxStoreRegistration registration,
        IOutboxStore singletonStore,
        ISqliteTransactionProvider? transactionProvider,
        SqliteTransactionalWriteMode writeMode,
        IOutboxEnvelopeFactory? envelopeFactory = null)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(singletonStore);

        _registration = registration;
        _singletonStore = singletonStore;
        _transactionProvider = transactionProvider;
        _writeMode = writeMode;
        _envelopeFactory = envelopeFactory;
    }

    /// <summary>
    ///     Resolves the transactional outbox store for the current scope.
    /// </summary>
    /// <returns>The bound store when an ambient transaction is active, or the singleton store when fallback is enabled.</returns>
    /// <exception cref="InvalidOperationException">
    ///     <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" /> is configured and no ambient
    ///     transaction is active.
    /// </exception>
    public ITransactionalOutboxStore ResolveStore()
    {
        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            return _registration.CreateTransactionalStore(connection, transaction);
        }

        if (_writeMode == SqliteTransactionalWriteMode.AllowImmediateCommit)
        {
            return (ITransactionalOutboxStore) _singletonStore;
        }

        throw new InvalidOperationException(
            "ITransactionalOutbox requires an active SQLite transaction. " +
            "Activate ISqliteTransactionProvider in the current scope (for example by registering SqliteUnitOfWork " +
            "or opening BEGIN IMMEDIATE in unit-of-work middleware) or register AllowImmediateCommit only for " +
            "development and tests.");
    }

    /// <inheritdoc />
    public Task<OutboxReceipt<TEvent>> EnqueueAsync<TEvent>(
        OutboxEnqueueItem<TEvent> item,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        return CreateBoundWriter().EnqueueAsync(item, cancellationToken);
    }

    /// <inheritdoc />
    public Task<OutboxReceipt> EnqueueAsync(
        OutboxEnqueueItem item,
        CancellationToken cancellationToken = default)
    {
        return CreateBoundWriter().EnqueueAsync(item, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxReceipt>> EnqueueBatchAsync(
        IReadOnlyList<OutboxEnqueueItem> items,
        CancellationToken cancellationToken = default)
    {
        return CreateBoundWriter().EnqueueBatchAsync(items, cancellationToken);
    }

    private StoreBoundTransactionalOutbox CreateBoundWriter()
    {
        if (_envelopeFactory is null)
        {
            throw new InvalidOperationException(
                "An IOutboxEnvelopeFactory is required to enqueue through SqliteTransactionalOutboxParticipant.");
        }

        return new StoreBoundTransactionalOutbox(ResolveStore(), _envelopeFactory);
    }
}
