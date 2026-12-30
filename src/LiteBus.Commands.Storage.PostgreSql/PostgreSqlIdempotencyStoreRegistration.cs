using System;
using Npgsql;

namespace LiteBus.Commands.Storage.PostgreSql;

/// <summary>
///     Captures PostgreSQL idempotency store configuration for schema startup tasks.
/// </summary>
public sealed class PostgreSqlIdempotencyStoreRegistration
{
    /// <summary>
    ///     Creates the registration that schema startup tasks read the data source and options from.
    /// </summary>
    /// <param name="dataSource">The data source claim statements open connections from.</param>
    /// <param name="options">The table, schema bootstrap, and claim timeout options.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dataSource" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlIdempotencyStoreRegistration(NpgsqlDataSource dataSource, PostgreSqlIdempotencyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(options);
        DataSource = dataSource;
        Options = options;
    }

    /// <summary>
    ///     Gets the PostgreSQL data source.
    /// </summary>
    public NpgsqlDataSource DataSource { get; }

    /// <summary>
    ///     Gets the idempotency store options.
    /// </summary>
    public PostgreSqlIdempotencyStoreOptions Options { get; }
}
