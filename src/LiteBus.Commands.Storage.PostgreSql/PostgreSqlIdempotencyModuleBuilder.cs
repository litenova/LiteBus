using System;
using Npgsql;

namespace LiteBus.Commands.Storage.PostgreSql;

/// <summary>
///     Configures the PostgreSQL idempotency storage module.
/// </summary>
/// <example>
///     <code><![CDATA[
///     commands.UsePostgreSqlIdempotencyStore(store =>
///     {
///         store.UseConnectionString("Host=localhost;Database=orders");
///     });
///     ]]></code>
/// </example>
public sealed class PostgreSqlIdempotencyModuleBuilder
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
    ///     Gets the idempotency store options.
    /// </summary>
    /// <value>
    ///     Default is a new <see cref="PostgreSqlIdempotencyStoreOptions" /> instance.
    /// </value>
    public PostgreSqlIdempotencyStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Gets a value indicating whether the schema initializer runs at host startup.
    /// </summary>
    internal bool IsSchemaInitializationEnabled { get; private set; } = true;

    /// <summary>
    ///     Uses an existing PostgreSQL data source.
    /// </summary>
    /// <param name="dataSource">The data source claim statements open connections from. The caller owns its disposal.</param>
    /// <returns>The same builder instance, so calls can chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    public PostgreSqlIdempotencyModuleBuilder UseDataSource(NpgsqlDataSource dataSource)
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
    public PostgreSqlIdempotencyModuleBuilder UseConnectionString(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        DataSource = NpgsqlDataSource.Create(connectionString);
        OwnsDataSource = true;
        return this;
    }

    /// <summary>
    ///     Replaces the default idempotency store options.
    /// </summary>
    /// <param name="options">The table, schema bootstrap, and claim timeout options to use.</param>
    /// <returns>The same builder instance, so calls can chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public PostgreSqlIdempotencyModuleBuilder UseOptions(PostgreSqlIdempotencyStoreOptions options)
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
    ///     Use this when a migration pipeline owns the idempotency table. The table must exist before the first claim,
    ///     or claims fail.
    /// </remarks>
    public PostgreSqlIdempotencyModuleBuilder DisableSchemaInitialization()
    {
        IsSchemaInitializationEnabled = false;
        return this;
    }
}
