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
    /// <summary>
    ///     The optional in-process work signal associated with the outbox store.
    /// </summary>
    private readonly SqliteOutboxWorkSignal? _workSignal;

    /// <summary>
    ///     The optional clock carried into transactional stores created from this registration.
    /// </summary>
    private readonly TimeProvider? _timeProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxStoreRegistration" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The outbox store options.</param>
    public SqliteOutboxStoreRegistration(SqliteConnectionFactory connectionFactory, SqliteOutboxStoreOptions options)
        : this(connectionFactory, options, null)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxStoreRegistration" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The outbox store options.</param>
    /// <param name="workSignal">The optional in-process work signal associated with the store.</param>
    public SqliteOutboxStoreRegistration(
        SqliteConnectionFactory connectionFactory,
        SqliteOutboxStoreOptions options,
        SqliteOutboxWorkSignal? workSignal)
        : this(connectionFactory, options, workSignal, null)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxStoreRegistration" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The outbox store options.</param>
    /// <param name="workSignal">The optional in-process work signal associated with the store.</param>
    /// <param name="timeProvider">
    ///     The optional clock carried into transactional stores created from this registration. When
    ///     <see langword="null" /> or <see cref="TimeProvider.System" />, those stores read the system clock.
    /// </param>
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
    ///     Gets the SQLite connection factory used by the outbox store.
    /// </summary>
    public SqliteConnectionFactory ConnectionFactory { get; }

    /// <summary>
    ///     Gets the outbox store options.
    /// </summary>
    public SqliteOutboxStoreOptions Options { get; }

    /// <summary>
    ///     Creates an outbox writer bound to an existing SQLite connection and transaction.
    /// </summary>
    /// <param name="connection">The existing open connection owned by the caller.</param>
    /// <param name="transaction">The transaction that should contain outbox writes.</param>
    /// <returns>A transactional outbox store participating in the supplied transaction.</returns>
    public ITransactionalOutboxStore CreateTransactionalStore(SqliteConnection connection, SqliteTransaction transaction)
    {
        var store = new SqliteOutboxStore(ConnectionFactory, Options, _workSignal, _timeProvider);
        return store.UseExistingConnection(connection, transaction);
    }
}
