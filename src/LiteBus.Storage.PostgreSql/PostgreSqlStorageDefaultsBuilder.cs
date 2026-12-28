using System;
using LiteBus.Storage.PostgreSql.Exceptions;
using Npgsql;

namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     Configures the shared PostgreSQL defaults applied to every PostgreSQL storage bridge without its own
///     data source.
/// </summary>
/// <example>
///     Register shared defaults once, before the storage bridges that should share them:
///     <code>
///         liteBus.UsePostgreSqlDefaults(postgres =>
///         {
///             postgres.UseConnectionString(configuration.GetConnectionString("OrdersDb")!);
///         });
///     </code>
/// </example>
public sealed class PostgreSqlStorageDefaultsBuilder
{
    /// <summary>
    ///     Shared data source the defaults carry.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> until <see cref="UseDataSource(NpgsqlDataSource)" /> or
    ///     <see cref="UseConnectionString(string)" /> is called.
    /// </value>
    public NpgsqlDataSource? DataSource { get; private set; }

    /// <summary>
    ///     Whether the defaults module disposes <see cref="DataSource" /> on shutdown.
    /// </summary>
    internal bool OwnsDataSource { get; private set; }

    /// <summary>
    ///     Whether bridges that did not disable schema initialization register their schema initializers.
    /// </summary>
    /// <value>Default is <see langword="true" />.</value>
    public bool EnableSchemaInitialization { get; private set; } = true;

    /// <summary>
    ///     Ambient transaction mode a bridge adopts when it enables ambient registration without naming a
    ///     different mode.
    /// </summary>
    /// <value>Default is <see cref="TransactionalWriteMode.RequireActiveTransaction" />.</value>
    public TransactionalWriteMode AmbientTransactionMode { get; private set; } =
        TransactionalWriteMode.RequireActiveTransaction;

    /// <summary>
    ///     Uses an existing PostgreSQL data source without taking ownership of its disposal.
    /// </summary>
    /// <param name="dataSource">The shared PostgreSQL data source.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     Use this overload when the application already builds and disposes an <see cref="NpgsqlDataSource" />.
    ///     The defaults module never disposes data sources supplied through this method.
    /// </remarks>
    public PostgreSqlStorageDefaultsBuilder UseDataSource(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        DataSource = dataSource;
        OwnsDataSource = false;
        return this;
    }

    /// <summary>
    ///     Creates a shared PostgreSQL data source from a connection string.
    /// </summary>
    /// <param name="connectionString">
    ///     A PostgreSQL connection string, for example
    ///     <c>Host=localhost;Database=orders;Username=app;Password=secret</c>.
    /// </param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentException"><paramref name="connectionString" /> is null or whitespace.</exception>
    /// <remarks>
    ///     The defaults module registers the created <see cref="NpgsqlDataSource" /> for container disposal, so
    ///     bridges that share it never close the pool early.
    /// </remarks>
    public PostgreSqlStorageDefaultsBuilder UseConnectionString(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        DataSource = PostgreSqlDataSourceFactory.CreateFromConnectionString(connectionString);
        OwnsDataSource = true;
        return this;
    }

    /// <summary>
    ///     Stops every PostgreSQL storage bridge from registering schema initialization startup work.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     Use this when an external migration pipeline owns the PostgreSQL tables. A bridge that disabled schema
    ///     initialization on its own builder stays disabled; this policy only narrows, never widens.
    /// </remarks>
    public PostgreSqlStorageDefaultsBuilder DisableSchemaInitialization()
    {
        EnableSchemaInitialization = false;
        return this;
    }

    /// <summary>
    ///     Sets the ambient transaction mode bridges adopt when they enable ambient registration without naming
    ///     a different mode.
    /// </summary>
    /// <param name="mode">The shared ambient transaction mode.</param>
    /// <returns>The current builder.</returns>
    public PostgreSqlStorageDefaultsBuilder UseAmbientTransactionMode(TransactionalWriteMode mode)
    {
        AmbientTransactionMode = mode;
        return this;
    }

    /// <summary>
    ///     Builds the immutable shared defaults snapshot the module registers.
    /// </summary>
    /// <returns>The configured shared PostgreSQL defaults.</returns>
    /// <exception cref="PostgreSqlStorageConfigurationException">No data source was configured.</exception>
    internal PostgreSqlStorageDefaults Build()
    {
        if (DataSource is null)
        {
            throw new PostgreSqlStorageConfigurationException(
                "Shared PostgreSQL defaults need a data source. " +
                "Call UseConnectionString(string) or UseDataSource(NpgsqlDataSource).");
        }

        return new PostgreSqlStorageDefaults
        {
            DataSource = DataSource,
            EnableSchemaInitialization = EnableSchemaInitialization,
            AmbientTransactionMode = AmbientTransactionMode
        };
    }
}
