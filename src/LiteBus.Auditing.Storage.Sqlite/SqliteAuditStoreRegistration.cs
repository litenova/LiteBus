using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Captures SQLite audit store configuration for schema startup tasks and diagnostic probes.
/// </summary>
public sealed class SqliteAuditStoreRegistration
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteAuditStoreRegistration" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The audit store options.</param>
    public SqliteAuditStoreRegistration(SqliteConnectionFactory connectionFactory, SqliteAuditStoreOptions options)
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
    ///     Gets the audit store options.
    /// </summary>
    public SqliteAuditStoreOptions Options { get; }
}
