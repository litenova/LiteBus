using System;
using LiteBus.Outbox.Abstractions;
using Npgsql;

namespace LiteBus.Outbox.Storage.PostgreSql;

/// <summary>
///     Holds the PostgreSQL data source and options registered for the outbox store.
/// </summary>
/// <remarks>
///     Consumed by schema bootstrap hosting and ambient transactional writers. Registered automatically by
///     <see cref="PostgreSqlOutboxModule" />.
/// </remarks>
public sealed class PostgreSqlOutboxStoreRegistration
{
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Creates a <see cref="PostgreSqlOutboxStoreRegistration" /> that carries
    ///     <paramref name="dataSource" /> and <paramref name="options" /> to bound stores and schema startup work.
    /// </summary>
    /// <param name="dataSource">The PostgreSQL data source the store opens connections from.</param>
    /// <param name="options">The outbox store options applied to every bound store.</param>
    /// <param name="timeProvider">
    ///     Optional clock for bound stores. When <see langword="null" /> or <see cref="TimeProvider.System" />,
    ///     bound stores keep the PostgreSQL database clock for lease statements.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dataSource" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlOutboxStoreRegistration(NpgsqlDataSource dataSource, PostgreSqlOutboxStoreOptions options, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(options);

        DataSource = dataSource;
        Options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    ///     PostgreSQL data source used by the outbox store.
    /// </summary>
    public NpgsqlDataSource DataSource { get; }

    /// <summary>
    ///     Outbox store options applied to every bound store.
    /// </summary>
    public PostgreSqlOutboxStoreOptions Options { get; }

    /// <summary>
    ///     Creates an outbox writer bound to an existing PostgreSQL connection and transaction.
    /// </summary>
    /// <param name="connection">The existing open connection owned by the caller.</param>
    /// <param name="transaction">The transaction that should contain outbox writes.</param>
    /// <returns>A transactional outbox store participating in the supplied transaction.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connection" /> or <paramref name="transaction" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="transaction" /> does not belong to <paramref name="connection" />.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="connection" /> is not open.</exception>
    public ITransactionalOutboxStore CreateTransactionalStore(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        var store = new PostgreSqlOutboxStore(DataSource, Options, _timeProvider);
        return store.UseExistingConnection(connection, transaction);
    }
}
