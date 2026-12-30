using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Captures SQLite idempotency store configuration for schema startup tasks and diagnostic probes.
/// </summary>
public sealed class SqliteIdempotencyStoreRegistration
{
    /// <summary>
    ///     Creates a registration that carries the SQLite connection factory and idempotency options to schema startup
    ///     tasks and diagnostic probes.
    /// </summary>
    /// <param name="connectionFactory">The factory that opens connections for the idempotency table.</param>
    /// <param name="options">The idempotency store options, including the table name and claim timeout.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connectionFactory" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public SqliteIdempotencyStoreRegistration(SqliteConnectionFactory connectionFactory, SqliteIdempotencyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = connectionFactory;
        Options = options;
    }

    /// <summary>
    ///     Gets the SQLite connection factory that opens connections for the idempotency table.
    /// </summary>
    public SqliteConnectionFactory ConnectionFactory { get; }

    /// <summary>
    ///     Gets the idempotency store options, including the table name and claim timeout.
    /// </summary>
    public SqliteIdempotencyStoreOptions Options { get; }
}
