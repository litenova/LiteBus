using System;
using Npgsql;

namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Holds the data source and options that recurring lease schema startup tasks and diagnostic checks read.
/// </summary>
public sealed class PostgreSqlRecurringLeaseRegistration
{
    /// <summary>
    ///     Creates a registration over the supplied data source and options for schema startup tasks to read.
    /// </summary>
    /// <param name="dataSource">The data source lease statements open connections from.</param>
    /// <param name="options">The lease table, schema bootstrap, and timing options.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dataSource" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlRecurringLeaseRegistration(NpgsqlDataSource dataSource, PostgreSqlRecurringLeaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(options);
        DataSource = dataSource;
        Options = options;
    }

    /// <summary>
    ///     Gets the data source that lease statements open connections from.
    /// </summary>
    /// <value>The data source supplied to the constructor.</value>
    public NpgsqlDataSource DataSource { get; }

    /// <summary>
    ///     Gets the lease table, schema bootstrap, and timing options.
    /// </summary>
    /// <value>The options supplied to the constructor.</value>
    public PostgreSqlRecurringLeaseOptions Options { get; }
}
