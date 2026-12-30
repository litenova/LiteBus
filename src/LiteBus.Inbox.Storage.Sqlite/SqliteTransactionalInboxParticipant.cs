using System;
using LiteBus.Inbox.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Resolves a bound <see cref="ITransactionalInboxStore" /> from the ambient SQLite transaction provider.
/// </summary>
public sealed class SqliteTransactionalInboxParticipant
{
    private readonly SqliteInboxStoreRegistration _registration;

    private readonly IInboxStore _singletonStore;

    private readonly ISqliteTransactionProvider? _transactionProvider;

    private readonly SqliteTransactionalWriteMode _writeMode;

    /// <summary>
    ///     Creates a participant that resolves a transaction-bound inbox store from the ambient SQLite transaction
    ///     provider.
    /// </summary>
    /// <param name="registration">The registration that supplies the connection factory and options for transaction-bound stores.</param>
    /// <param name="singletonStore">The singleton inbox store registered for processors and auto-commit acceptance.</param>
    /// <param name="transactionProvider">The optional ambient transaction provider supplied by the application.</param>
    /// <param name="writeMode">The transactional write mode configured on the module builder.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="registration" /> or <paramref name="singletonStore" /> is <see langword="null" />.
    /// </exception>
    public SqliteTransactionalInboxParticipant(
        SqliteInboxStoreRegistration registration,
        IInboxStore singletonStore,
        ISqliteTransactionProvider? transactionProvider,
        SqliteTransactionalWriteMode writeMode)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(singletonStore);
        _registration = registration;
        _singletonStore = singletonStore;
        _transactionProvider = transactionProvider;
        _writeMode = writeMode;
    }

    /// <summary>
    ///     Resolves the transactional inbox store for the current scope.
    /// </summary>
    /// <returns>The bound store when an ambient transaction is active, or the singleton store when fallback is enabled.</returns>
    /// <exception cref="InvalidOperationException">
    ///     <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" /> is configured and no ambient
    ///     transaction is active.
    /// </exception>
    public ITransactionalInboxStore ResolveStore()
    {
        if (_transactionProvider?.TryGetCurrent(out var connection, out var transaction) == true)
        {
            return _registration.CreateTransactionalStore(connection, transaction);
        }

        if (_writeMode == SqliteTransactionalWriteMode.AllowImmediateCommit)
        {
            return (ITransactionalInboxStore) _singletonStore;
        }

        throw new InvalidOperationException(
            "ITransactionalInbox requires an active SQLite transaction. " +
            "Activate ISqliteTransactionProvider in the current scope (for example by registering SqliteUnitOfWork) " +
            "or configure SqliteTransactionalWriteMode.AllowImmediateCommit only for development and tests.");
    }
}
