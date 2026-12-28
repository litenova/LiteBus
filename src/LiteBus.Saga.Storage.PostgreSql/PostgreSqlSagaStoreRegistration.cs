using System;
using Npgsql;

namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     Captures PostgreSQL saga store configuration for schema startup tasks.
/// </summary>
public sealed class PostgreSqlSagaStoreRegistration
{
    /// <summary>
    ///     Creates a <see cref="PostgreSqlSagaStoreRegistration" /> that carries <paramref name="dataSource" /> and
    ///     <paramref name="options" /> to schema startup work.
    /// </summary>
    /// <param name="dataSource">The PostgreSQL data source the store opens connections from.</param>
    /// <param name="options">The saga store options applied to the store and schema startup work.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dataSource" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlSagaStoreRegistration(NpgsqlDataSource dataSource, PostgreSqlSagaStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(options);
        DataSource = dataSource;
        Options = options;
    }

    /// <summary>
    ///     PostgreSQL data source the store opens connections from.
    /// </summary>
    public NpgsqlDataSource DataSource { get; }

    /// <summary>
    ///     Saga store options applied to the store and schema startup work.
    /// </summary>
    public PostgreSqlSagaStoreOptions Options { get; }
}
