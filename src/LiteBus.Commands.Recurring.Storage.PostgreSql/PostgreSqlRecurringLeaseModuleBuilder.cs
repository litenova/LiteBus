using System;
using Npgsql;

namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Configures PostgreSQL single-flight leases for recurring commands: data source, lease options, and schema
///     initialization.
/// </summary>
/// <example>
///     Configure the lease with a connection string and a 30-second lease duration:
///     <code>
///         commands.UsePostgreSqlRecurringLease(postgres =>
///         {
///             postgres.UseConnectionString("Host=localhost;Database=orders");
///             postgres.UseOptions(new PostgreSqlRecurringLeaseOptions
///             {
///                 LeaseDuration = TimeSpan.FromSeconds(30)
///             });
///         });
///     </code>
/// </example>
public sealed class PostgreSqlRecurringLeaseModuleBuilder
{
    /// <summary>
    ///     Gets the configured PostgreSQL data source.
    /// </summary>
    internal NpgsqlDataSource? DataSource { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether this builder created the data source and owns disposal.
    /// </summary>
    internal bool OwnsDataSource { get; private set; }

    /// <summary>
    ///     Gets the recurring lease options.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="PostgreSqlRecurringLeaseOptions" /> instance.
    /// </value>
    public PostgreSqlRecurringLeaseOptions Options { get; private set; } = new();

    /// <summary>
    ///     Gets a value indicating whether the schema initializer runs at host startup.
    /// </summary>
    internal bool IsSchemaInitializationEnabled { get; private set; } = true;

    /// <summary>
    ///     Uses an existing data source that the caller continues to own and dispose.
    /// </summary>
    /// <param name="dataSource">The data source lease statements open connections from. The caller owns its disposal.</param>
    /// <returns>The same builder instance, so calls can chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    public PostgreSqlRecurringLeaseModuleBuilder UseDataSource(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        DataSource = dataSource;
        OwnsDataSource = false;
        return this;
    }

    /// <summary>
    ///     Creates a PostgreSQL data source from a connection string.
    /// </summary>
    /// <param name="connectionString">The PostgreSQL connection string the created data source opens connections with.</param>
    /// <returns>The same builder instance, so calls can chain.</returns>
    /// <exception cref="ArgumentException"><paramref name="connectionString" /> is null, empty, or whitespace.</exception>
    /// <remarks>
    ///     The module owns the created data source and disposes it with the container.
    /// </remarks>
    public PostgreSqlRecurringLeaseModuleBuilder UseConnectionString(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        DataSource = NpgsqlDataSource.Create(connectionString);
        OwnsDataSource = true;
        return this;
    }

    /// <summary>
    ///     Replaces the default recurring lease options.
    /// </summary>
    /// <param name="options">The lease table, schema bootstrap, and timing options to use.</param>
    /// <returns>The same builder instance, so calls can chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public PostgreSqlRecurringLeaseModuleBuilder UseOptions(PostgreSqlRecurringLeaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }

    /// <summary>
    ///     Disables automatic schema initialization on host startup.
    /// </summary>
    /// <returns>The same builder instance, so calls can chain.</returns>
    /// <remarks>
    ///     Use this when a migration pipeline owns the leases table. The table must still exist before the first pass
    ///     acquires a lease, or acquisition fails.
    /// </remarks>
    public PostgreSqlRecurringLeaseModuleBuilder DisableSchemaInitialization()
    {
        IsSchemaInitializationEnabled = false;
        return this;
    }
}
