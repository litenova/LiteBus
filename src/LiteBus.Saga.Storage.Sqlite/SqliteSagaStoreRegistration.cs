using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Captures SQLite saga store configuration for schema startup tasks and diagnostic checks.
/// </summary>
public sealed class SqliteSagaStoreRegistration
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteSagaStoreRegistration" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The saga store options.</param>
    public SqliteSagaStoreRegistration(SqliteConnectionFactory connectionFactory, SqliteSagaStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = connectionFactory;
        Options = options;
    }

    /// <summary>
    ///     Gets the SQLite connection factory.
    /// </summary>
    public SqliteConnectionFactory ConnectionFactory { get; }

    /// <summary>
    ///     Gets the saga store options.
    /// </summary>
    public SqliteSagaStoreOptions Options { get; }
}
