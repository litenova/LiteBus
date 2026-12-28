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
    private readonly SqliteInboxWorkSignal? _workSignal;

    private readonly TimeProvider? _timeProvider;

    /// <summary>
    ///     Creates a registration that carries the SQLite connection factory, inbox options, optional work signal,
    ///     and optional clock to stores bound from it.
    /// </summary>
    /// <param name="connectionFactory">The factory that opens connections for the inbox table.</param>
    /// <param name="options">The inbox store options, including the table name and startup schema flags.</param>
    /// <param name="workSignal">
    ///     The optional work signal notified on direct store writes, or <see langword="null" /> when no signal is
    ///     supplied.
    /// </param>
    /// <param name="timeProvider">The optional clock bound stores use for lease and terminal timestamps.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connectionFactory" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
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
    ///     Gets the inbox store options, including the table name and startup schema flags.
    /// </summary>
    public SqliteInboxStoreOptions Options { get; }

    /// <summary>
    ///     Creates an inbox writer bound to an existing SQLite connection and transaction.
    /// </summary>
    /// <param name="connection">The existing open connection owned by the caller.</param>
    /// <param name="transaction">The transaction that should contain inbox writes.</param>
    /// <returns>A transactional inbox store participating in the supplied transaction.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connection" /> or <paramref name="transaction" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="transaction" /> does not belong to <paramref name="connection" />.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="connection" /> is not open.</exception>
    public ITransactionalInboxStore CreateTransactionalStore(SqliteConnection connection, SqliteTransaction transaction)
    {
        var store = new SqliteInboxStore(ConnectionFactory, Options, _workSignal, _timeProvider);
        return store.UseExistingConnection(connection, transaction);
    }
}
