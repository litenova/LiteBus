using System;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Captures SQLite recurring lease configuration for schema startup tasks and diagnostic probes.
/// </summary>
public sealed class SqliteRecurringLeaseRegistration
{
    /// <summary>
    ///     Creates a registration that carries the SQLite connection factory and recurring lease options to schema
    ///     startup tasks and diagnostic probes.
    /// </summary>
    /// <param name="connectionFactory">The factory that opens connections for the lease and occurrence tables.</param>
    /// <param name="options">The recurring lease options, including table names and lease timing.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="connectionFactory" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public SqliteRecurringLeaseRegistration(SqliteConnectionFactory connectionFactory, SqliteRecurringLeaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(options);
        ConnectionFactory = connectionFactory;
        Options = options;
    }

    /// <summary>
    ///     Gets the SQLite connection factory that opens connections for the lease and occurrence tables.
    /// </summary>
    public SqliteConnectionFactory ConnectionFactory { get; }

    /// <summary>
    ///     Gets the recurring lease options, including table names and lease timing.
    /// </summary>
    public SqliteRecurringLeaseOptions Options { get; }
}
