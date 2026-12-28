using System;
using Npgsql;

namespace LiteBus.Auditing.Storage.PostgreSql;

/// <summary>
///     PostgreSQL audit store configuration shared by schema startup tasks and diagnostic probes.
/// </summary>
public sealed class PostgreSqlAuditStoreRegistration
{
    /// <summary>
    ///     Creates a registration pairing a data source with audit store options.
    /// </summary>
    /// <param name="dataSource">PostgreSQL data source the audit tables live on.</param>
    /// <param name="options">Audit store options with schema and table names.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dataSource" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlAuditStoreRegistration(NpgsqlDataSource dataSource, PostgreSqlAuditStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(options);
        DataSource = dataSource;
        Options = options;
    }

    /// <summary>
    ///     PostgreSQL data source the audit tables live on.
    /// </summary>
    public NpgsqlDataSource DataSource { get; }

    /// <summary>
    ///     Audit store options with schema and table names.
    /// </summary>
    public PostgreSqlAuditStoreOptions Options { get; }
}
