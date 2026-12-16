using System;
using LiteBus.Outbox.Abstractions;
using Npgsql;

namespace LiteBus.Outbox.Storage.PostgreSql;

/// <summary>
///     Holds the PostgreSQL data source and options registered for the outbox store.
/// </summary>
/// <remarks>
///     This registration is consumed by optional schema bootstrap hosting, ambient transactional writers, and is
///     registered
///     automatically by <see cref="PostgreSqlOutboxModule" />.
/// </remarks>
public sealed class PostgreSqlOutboxStoreRegistration
{
    /// <summary>
    ///     The clock carried into bound stores created from this registration.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlOutboxStoreRegistration" /> class.
    /// </summary>
    /// <param name="dataSource">The PostgreSQL data source.</param>
    /// <param name="options">The outbox store options.</param>
    /// <param name="timeProvider">
    ///     Optional clock for bound stores. When <see langword="null" /> or <see cref="TimeProvider.System" />,
    ///     bound stores keep the PostgreSQL database clock for lease statements.
    /// </param>
    public PostgreSqlOutboxStoreRegistration(NpgsqlDataSource dataSource, PostgreSqlOutboxStoreOptions options, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(options);

        DataSource = dataSource;
        Options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    ///     Gets the PostgreSQL data source used by the outbox store.
    /// </summary>
    public NpgsqlDataSource DataSource { get; }

    /// <summary>
    ///     Gets the outbox store options.
    /// </summary>
    public PostgreSqlOutboxStoreOptions Options { get; }

    /// <summary>
    ///     Creates an outbox writer bound to an existing PostgreSQL connection and transaction.
    /// </summary>
    /// <param name="connection">The existing open connection owned by the caller.</param>
    /// <param name="transaction">The transaction that should contain outbox writes.</param>
    /// <returns>A transactional outbox store participating in the supplied transaction.</returns>
    public ITransactionalOutboxStore CreateTransactionalStore(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        var store = new PostgreSqlOutboxStore(DataSource, Options, _timeProvider);
        return store.UseExistingConnection(connection, transaction);
    }
}
