using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     SQLite audit store configuration shared by schema startup tasks and diagnostic probes.
/// </summary>
public sealed class SqliteAuditStoreRegistration
{
    /// <summary>
    ///     Creates a registration pairing a connection factory with audit store options.
    /// </summary>
    /// <param name="connectionFactory">SQLite connection factory the audit tables are accessed through.</param>
    /// <param name="options">Audit store options with table names.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connectionFactory" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public SqliteAuditStoreRegistration(SqliteConnectionFactory connectionFactory, SqliteAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = connectionFactory;
        Options = options;
    }

    /// <summary>
    ///     SQLite connection factory the audit tables are accessed through.
    /// </summary>
    public SqliteConnectionFactory ConnectionFactory { get; }

    /// <summary>
    ///     Audit store options with table names.
    /// </summary>
    public SqliteAuditStoreOptions Options { get; }
}
