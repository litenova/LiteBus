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
    /// <summary>
    ///     Gets the SQLite store registration used to create bound writer stores.
    /// </summary>
    private readonly SqliteOutboxStoreRegistration _registration;

    /// <summary>
    ///     Gets the singleton outbox store used when immediate commit fallback is enabled.
    /// </summary>
    private readonly IOutboxStore _singletonStore;

    /// <summary>
    ///     Gets the optional ambient transaction provider supplied by the application.
    /// </summary>
    private readonly ISqliteTransactionProvider? _transactionProvider;

    /// <summary>
    ///     Gets the transactional write mode configured on the SQLite outbox module builder.
    /// </summary>
    private readonly SqliteTransactionalWriteMode _writeMode;

    /// <summary>
    ///     Gets the envelope factory used when writing through <see cref="ITransactionalOutbox" />.
    /// </summary>
    private readonly IOutboxEnvelopeFactory? _envelopeFactory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteTransactionalOutboxParticipant" /> class.
    /// </summary>
    /// <param name="registration">The SQLite store registration.</param>
    /// <param name="singletonStore">The singleton outbox store registered for processors and auto-commit enqueue.</param>
    /// <param name="transactionProvider">The optional ambient transaction provider supplied by the application.</param>
    /// <param name="writeMode">The transactional write mode configured on the module builder.</param>
    /// <param name="envelopeFactory">The optional envelope factory used when enqueuing directly through the participant.</param>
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
    ///     Thrown when <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" /> is configured and no ambient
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

    /// <summary>
    ///     Creates a <see cref="StoreBoundTransactionalOutbox" /> bound to the current ambient transaction.
    /// </summary>
    /// <returns>The bound transactional outbox writer.</returns>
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
