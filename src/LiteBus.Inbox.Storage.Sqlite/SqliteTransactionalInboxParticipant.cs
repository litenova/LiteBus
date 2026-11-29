using System;
using LiteBus.Inbox.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Resolves a bound <see cref="ITransactionalInboxStore" /> from the ambient SQLite transaction provider.
/// </summary>
public sealed class SqliteTransactionalInboxParticipant
{
    /// <summary>
    ///     Gets the SQLite store registration used to create bound writer stores.
    /// </summary>
    private readonly SqliteInboxStoreRegistration _registration;

    /// <summary>
    ///     Gets the singleton inbox store used when immediate commit fallback is enabled.
    /// </summary>
    private readonly IInboxStore _singletonStore;

    /// <summary>
    ///     Gets the optional ambient transaction provider supplied by the application.
    /// </summary>
    private readonly ISqliteTransactionProvider? _transactionProvider;

    /// <summary>
    ///     Gets the transactional write mode configured on the SQLite inbox module builder.
    /// </summary>
    private readonly SqliteTransactionalWriteMode _writeMode;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteTransactionalInboxParticipant" /> class.
    /// </summary>
    /// <param name="registration">The SQLite store registration.</param>
    /// <param name="singletonStore">The singleton inbox store registered for processors and auto-commit acceptance.</param>
    /// <param name="transactionProvider">The optional ambient transaction provider supplied by the application.</param>
    /// <param name="writeMode">The transactional write mode configured on the module builder.</param>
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
    ///     Thrown when <see cref="SqliteTransactionalWriteMode.RequireActiveTransaction" /> is configured and no ambient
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
