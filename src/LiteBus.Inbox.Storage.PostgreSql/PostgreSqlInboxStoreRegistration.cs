using System;
using LiteBus.Inbox.Abstractions;
using Npgsql;

namespace LiteBus.Inbox.Storage.PostgreSql;

/// <summary>
///     Holds the PostgreSQL data source and options registered for the inbox store.
/// </summary>
/// <remarks>
///     <see cref="PostgreSqlInboxModule" /> registers this automatically. Schema bootstrap hosting and ambient
///     transactional writers read the data source, options, and clock from it.
/// </remarks>
public sealed class PostgreSqlInboxStoreRegistration
{
    private readonly TimeProvider? _timeProvider;

    /// <summary>
    ///     Creates the registration that schema bootstrap and transactional writers read configuration from.
    /// </summary>
    /// <param name="dataSource">The data source store statements open connections from.</param>
    /// <param name="options">The inbox store options.</param>
    /// <param name="timeProvider">
    ///     Optional clock for stores created from this registration. When <see langword="null" /> or
    ///     <see cref="TimeProvider.System" />, created stores read the PostgreSQL database clock.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dataSource" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlInboxStoreRegistration(
        NpgsqlDataSource dataSource,
        PostgreSqlInboxStoreOptions options,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        DataSource = dataSource;
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        _timeProvider = timeProvider;
    }

    /// <summary>
    ///     Gets the PostgreSQL data source used by the inbox store.
    /// </summary>
    public NpgsqlDataSource DataSource { get; }

    /// <summary>
    ///     Gets the inbox store options.
    /// </summary>
    public PostgreSqlInboxStoreOptions Options { get; }

    /// <summary>
    ///     Creates an inbox writer bound to an existing PostgreSQL connection and transaction.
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
    public ITransactionalInboxStore CreateTransactionalStore(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        var store = new PostgreSqlInboxStore(DataSource, Options, _timeProvider);
        return store.UseExistingConnection(connection, transaction);
    }
}
