using System;
using LiteBus.Inbox.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Holds the SQLite connection factory and options registered for the inbox store.
/// </summary>
/// <remarks>
///     This registration is consumed by optional schema bootstrap hosting and ambient transactional writers, and is
///     registered automatically by <see cref="SqliteInboxModule" />.
/// </remarks>
public sealed class SqliteInboxStoreRegistration
{
    /// <summary>
    ///     The optional work signal shared with bound stores when immediate commit mode is active.
    /// </summary>
    private readonly SqliteInboxWorkSignal? _workSignal;

    /// <summary>
    ///     The optional clock shared with bound stores created from this registration.
    /// </summary>
    private readonly TimeProvider? _timeProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxStoreRegistration" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The inbox store options.</param>
    /// <param name="workSignal">The optional work signal to notify on direct store writes.</param>
    /// <param name="timeProvider">The optional clock bound stores use for lease and terminal timestamps.</param>
    public SqliteInboxStoreRegistration(
        SqliteConnectionFactory connectionFactory,
        SqliteInboxStoreOptions options,
        SqliteInboxWorkSignal? workSignal = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = connectionFactory;
        Options = options;
        _workSignal = workSignal;
        _timeProvider = timeProvider;
    }

    /// <summary>
    ///     Gets the SQLite connection factory used by the inbox store.
    /// </summary>
    public SqliteConnectionFactory ConnectionFactory { get; }

    /// <summary>
    ///     Gets the inbox store options.
    /// </summary>
    public SqliteInboxStoreOptions Options { get; }

    /// <summary>
    ///     Creates an inbox writer bound to an existing SQLite connection and transaction.
    /// </summary>
    /// <param name="connection">The existing open connection owned by the caller.</param>
    /// <param name="transaction">The transaction that should contain inbox writes.</param>
    /// <returns>A transactional inbox store participating in the supplied transaction.</returns>
    public ITransactionalInboxStore CreateTransactionalStore(SqliteConnection connection, SqliteTransaction transaction)
    {
        var store = new SqliteInboxStore(ConnectionFactory, Options, _workSignal, _timeProvider);
        return store.UseExistingConnection(connection, transaction);
    }
}
