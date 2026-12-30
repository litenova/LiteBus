using System;
using LiteBus.Outbox.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Holds the SQLite connection factory and options registered for the outbox store.
/// </summary>
/// <remarks>
///     This registration is consumed by optional schema bootstrap hosting and ambient transactional writers, and is
///     registered automatically by <see cref="SqliteOutboxModule" />.
/// </remarks>
public sealed class SqliteOutboxStoreRegistration
{
    private readonly SqliteOutboxWorkSignal? _workSignal;

    private readonly TimeProvider? _timeProvider;

    /// <summary>
    ///     Creates a registration with no work signal and the system clock.
    /// </summary>
    /// <param name="connectionFactory">Factory that opens the connections the outbox store uses.</param>
    /// <param name="options">Outbox table and schema startup options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> or <paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteOutboxStoreRegistration(SqliteConnectionFactory connectionFactory, SqliteOutboxStoreOptions options)
        : this(connectionFactory, options, null)
    {
    }

    /// <summary>
    ///     Creates a registration with a work signal and the system clock.
    /// </summary>
    /// <param name="connectionFactory">Factory that opens the connections the outbox store uses.</param>
    /// <param name="options">Outbox table and schema startup options.</param>
    /// <param name="workSignal">Signal raised after a committed insert. <see langword="null" /> disables wake-up signalling.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> or <paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteOutboxStoreRegistration(
        SqliteConnectionFactory connectionFactory,
        SqliteOutboxStoreOptions options,
        SqliteOutboxWorkSignal? workSignal)
        : this(connectionFactory, options, workSignal, null)
    {
    }

    /// <summary>
    ///     Creates a registration that carries a work signal and clock into transactional stores.
    /// </summary>
    /// <param name="connectionFactory">Factory that opens the connections the outbox store uses.</param>
    /// <param name="options">Outbox table and schema startup options.</param>
    /// <param name="workSignal">Signal raised after a committed insert. <see langword="null" /> disables wake-up signalling.</param>
    /// <param name="timeProvider">
    ///     Clock carried into transactional stores created from this registration.
    ///     <see langword="null" /> or <see cref="TimeProvider.System" /> reads the system clock.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> or <paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteOutboxStoreRegistration(
        SqliteConnectionFactory connectionFactory,
        SqliteOutboxStoreOptions options,
        SqliteOutboxWorkSignal? workSignal,
        TimeProvider? timeProvider)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(options);

        ConnectionFactory = connectionFactory;
        Options = options;
        _workSignal = workSignal;
        _timeProvider = timeProvider;
    }

    /// <summary>
    ///     Connection factory the outbox store uses to open connections.
    /// </summary>
    public SqliteConnectionFactory ConnectionFactory { get; }

    /// <summary>
    ///     Outbox table and schema startup options.
    /// </summary>
    public SqliteOutboxStoreOptions Options { get; }

    /// <summary>
    ///     Creates an outbox writer bound to an existing SQLite connection and transaction.
    /// </summary>
    /// <param name="connection">The open connection that owns the command lifetime. The caller keeps ownership.</param>
    /// <param name="transaction">The transaction that contains every write from the returned store.</param>
    /// <returns>A transactional outbox store bound to the supplied transaction.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> or <paramref name="transaction" /> is <see langword="null" />.</exception>
    public ITransactionalOutboxStore CreateTransactionalStore(SqliteConnection connection, SqliteTransaction transaction)
    {
        var store = new SqliteOutboxStore(ConnectionFactory, Options, _workSignal, _timeProvider);
        return store.UseExistingConnection(connection, transaction);
    }
}
