using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Captures SQLite idempotency store configuration for schema startup tasks and diagnostic probes.
/// </summary>
public sealed class SqliteIdempotencyStoreRegistration
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteIdempotencyStoreRegistration" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The idempotency store options.</param>
    public SqliteIdempotencyStoreRegistration(SqliteConnectionFactory connectionFactory, SqliteIdempotencyStoreOptions options)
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
    ///     Gets the idempotency store options.
    /// </summary>
    public SqliteIdempotencyStoreOptions Options { get; }
}
