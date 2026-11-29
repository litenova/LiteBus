using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Captures SQLite recurring lease configuration for schema startup tasks and diagnostic probes.
/// </summary>
public sealed class SqliteRecurringLeaseRegistration
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteRecurringLeaseRegistration" /> class.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The recurring lease options.</param>
    public SqliteRecurringLeaseRegistration(SqliteConnectionFactory connectionFactory, SqliteRecurringLeaseOptions options)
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
    ///     Gets the recurring lease options.
    /// </summary>
    public SqliteRecurringLeaseOptions Options { get; }
}
