using System;
using LiteBus.Inbox.Abstractions;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Inbox.Storage.PostgreSql;

/// <summary>
///     Resolves a bound <see cref="ITransactionalInboxStore" /> from the ambient PostgreSQL transaction provider.
/// </summary>
public sealed class PostgreSqlTransactionalInboxParticipant
{
    private readonly PostgreSqlInboxStoreRegistration _registration;

    private readonly IInboxStore _singletonStore;

    private readonly IPostgreSqlTransactionProvider? _transactionProvider;

    private readonly TransactionalWriteMode _writeMode;

    /// <summary>
    ///     Creates the participant that resolves transactional inbox stores for the current scope.
    /// </summary>
    /// <param name="registration">Creates transactional stores bound to the ambient connection and transaction.</param>
    /// <param name="singletonStore">The singleton inbox store registered for processors and auto-commit acceptance.</param>
    /// <param name="transactionProvider">
    ///     The ambient transaction provider supplied by the application, or <see langword="null" /> when the
    ///     application supplies no ambient transaction.
    /// </param>
    /// <param name="writeMode">
    ///     Behavior when no ambient transaction is active: return the singleton store, or refuse with an exception.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="registration" /> or <paramref name="singletonStore" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlTransactionalInboxParticipant(
        PostgreSqlInboxStoreRegistration registration,
        IInboxStore singletonStore,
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
    ///     Resolves the transactional inbox store for the current scope.
    /// </summary>
    /// <returns>The bound store when an ambient transaction is active, or the singleton store when fallback is enabled.</returns>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when <see cref="TransactionalWriteMode.RequireActiveTransaction" /> is configured and no ambient transaction
    ///     is active.
    /// </exception>
    public ITransactionalInboxStore ResolveStore()
    {
        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            return _registration.CreateTransactionalStore(connection!, transaction!);
        }

        if (_writeMode == TransactionalWriteMode.AllowImmediateCommit)
        {
            return (ITransactionalInboxStore) _singletonStore;
        }

        throw new InvalidOperationException(
            "ITransactionalInbox requires an active PostgreSQL transaction. " +
            "Activate IPostgreSqlTransactionProvider in the current scope (for example by opening BeginTransactionAsync " +
            "in unit-of-work middleware) or register AllowImmediateCommit only for development and tests. " +
            "Another ORM or document library joins the same transaction rather than owning one: pass the connection " +
            "and transaction this provider exposes to it, for example Marten's SessionOptions.ForTransaction.");
    }
}
