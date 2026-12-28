using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Captures SQLite saga store configuration for schema startup tasks and diagnostic checks.
/// </summary>
public sealed class SqliteSagaStoreRegistration
{
    /// <summary>
    ///     Creates a registration that carries the saga connection factory and options to startup work.
    /// </summary>
    /// <param name="connectionFactory">Factory that opens the connections the saga store uses.</param>
    /// <param name="options">Saga table and schema startup options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> or <paramref name="options" /> is <see langword="null" />.</exception>
    public SqliteSagaStoreRegistration(SqliteConnectionFactory connectionFactory, SqliteSagaStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = connectionFactory;
        Options = options;
    }

    /// <summary>
    ///     Connection factory the saga store uses to open connections.
    /// </summary>
    public SqliteConnectionFactory ConnectionFactory { get; }

    /// <summary>
    ///     Saga table and schema startup options.
    /// </summary>
    public SqliteSagaStoreOptions Options { get; }
}
