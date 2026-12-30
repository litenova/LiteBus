using System;
using LiteBus.Outbox.Abstractions;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Outbox.Storage.PostgreSql;

/// <summary>
///     Resolves a bound <see cref="ITransactionalOutboxStore" /> from the ambient PostgreSQL transaction provider.
/// </summary>
public sealed class PostgreSqlTransactionalOutboxParticipant
{
    private readonly PostgreSqlOutboxStoreRegistration _registration;

    private readonly IOutboxStore _singletonStore;

    private readonly IPostgreSqlTransactionProvider? _transactionProvider;

    private readonly TransactionalWriteMode _writeMode;

    /// <summary>
    ///     Creates a <see cref="PostgreSqlTransactionalOutboxParticipant" /> that resolves a bound store from
    ///     <paramref name="transactionProvider" /> for the current scope.
    /// </summary>
    /// <param name="registration">The PostgreSQL store registration that creates bound stores.</param>
    /// <param name="singletonStore">The singleton outbox store registered for processors and auto-commit enqueue.</param>
    /// <param name="transactionProvider">The optional ambient transaction provider supplied by the application, or <see langword="null" /> when none is bound.</param>
    /// <param name="writeMode">The transactional write mode configured on the module builder.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="registration" /> or <paramref name="singletonStore" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlTransactionalOutboxParticipant(
        PostgreSqlOutboxStoreRegistration registration,
        IOutboxStore singletonStore,
        IPostgreSqlTransactionProvider? transactionProvider,
        TransactionalWriteMode writeMode)
    {
        ArgumentNullException.ThrowIfNull(registration);

        _registration = registration;
        ArgumentNullException.ThrowIfNull(singletonStore);

        _singletonStore = singletonStore;
        _transactionProvider = transactionProvider;
        _writeMode = writeMode;
    }

    /// <summary>
    ///     Resolves the transactional outbox store for the current scope.
    /// </summary>
    /// <returns>The bound store when an ambient transaction is active, or the singleton store when fallback is enabled.</returns>
    /// <exception cref="InvalidOperationException">
    ///     <see cref="TransactionalWriteMode.RequireActiveTransaction" /> is configured and no ambient transaction is
    ///     active in the current scope.
    /// </exception>
    public ITransactionalOutboxStore ResolveStore()
    {
        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            return _registration.CreateTransactionalStore(connection!, transaction!);
        }

        if (_writeMode == TransactionalWriteMode.AllowImmediateCommit)
        {
            return (ITransactionalOutboxStore) _singletonStore;
        }

        throw new InvalidOperationException(
            "ITransactionalOutbox requires an active PostgreSQL transaction. " +
            "Activate IPostgreSqlTransactionProvider in the current scope (for example by opening BeginTransactionAsync " +
            "in unit-of-work middleware) or register AllowImmediateCommit only for development and tests. " +
            "Another ORM or document library joins the same transaction rather than owning one: pass the connection " +
            "and transaction this provider exposes to it, for example Marten's SessionOptions.ForTransaction. " +
            "A Marten application whose session also serves reads can call UseMartenTransactionalOutbox() from " +
            "LiteBus.Outbox.Storage.Marten instead.");
    }
}
