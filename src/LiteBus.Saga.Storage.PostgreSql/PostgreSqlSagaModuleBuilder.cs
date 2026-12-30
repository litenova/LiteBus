using System;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     Configures the PostgreSQL saga storage module.
/// </summary>
/// <example>
///     Register with a connection string when the module should own the created data source:
///     <code>
///         sagaBuilder.UsePostgreSqlStorage(postgres =>
///         {
///             postgres.UseConnectionString(configuration.GetConnectionString("OrdersDb")!);
///         });
///     </code>
/// </example>
public sealed class PostgreSqlSagaModuleBuilder
{
    /// <summary>
    ///     Configured PostgreSQL data source, or <see langword="null" /> until one is set.
    /// </summary>
    internal NpgsqlDataSource? DataSource { get; private set; }

    /// <summary>
    ///     Whether this builder created the data source and owns disposal.
    /// </summary>
    internal bool OwnsDataSource { get; private set; }

    /// <summary>
    ///     Saga store options applied when the module builds.
    /// </summary>
    /// <value>Default is a new <see cref="PostgreSqlSagaStoreOptions" /> instance.</value>
    public PostgreSqlSagaStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Whether a scoped saga store resolved through the ambient PostgreSQL transaction provider is registered.
    /// </summary>
    /// <value>Default is <see langword="false" />.</value>
    public bool EnableAmbientTransactionProviderRegistration { get; private set; }

    /// <summary>
    ///     Transactional write mode used when ambient registration is enabled.
    /// </summary>
    /// <value>Default is <see cref="TransactionalWriteMode.RequireActiveTransaction" />.</value>
    public TransactionalWriteMode TransactionalWriteMode { get; private set; } = TransactionalWriteMode.RequireActiveTransaction;

    /// <summary>
    ///     Whether the caller named an explicit ambient transaction mode through
    ///     <see cref="EnableAmbientTransactionProvider(TransactionalWriteMode)" />.
    /// </summary>
    internal bool AmbientTransactionModeConfigured { get; private set; }

    /// <summary>
    ///     Whether schema initialization is registered. Default is <see langword="true" />.
    /// </summary>
    internal bool IsSchemaInitializationEnabled { get; private set; } = true;

    /// <summary>
    ///     Stores an existing PostgreSQL data source for the saga store.
    /// </summary>
    /// <param name="dataSource">The PostgreSQL data source the application already owns and disposes.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     The module does not dispose data sources supplied through this method.
    /// </remarks>
    public PostgreSqlSagaModuleBuilder UseDataSource(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        DataSource = dataSource;
        OwnsDataSource = false;
        return this;
    }

    /// <summary>
    ///     Creates a PostgreSQL data source from a connection string for the saga store.
    /// </summary>
    /// <param name="connectionString">The PostgreSQL connection string used to create the owned data source.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentException"><paramref name="connectionString" /> is null or whitespace.</exception>
    public PostgreSqlSagaModuleBuilder UseConnectionString(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        DataSource = NpgsqlDataSource.Create(connectionString);
        OwnsDataSource = true;
        return this;
    }

    /// <summary>
    ///     Sets the saga store options.
    /// </summary>
    /// <param name="options">The saga store options applied when the module builds.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public PostgreSqlSagaModuleBuilder UseOptions(PostgreSqlSagaStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        return this;
    }

    /// <summary>
    ///     Disables automatic schema initialization on host startup.
    /// </summary>
    /// <returns>The current builder.</returns>
    public PostgreSqlSagaModuleBuilder DisableSchemaInitialization()
    {
        IsSchemaInitializationEnabled = false;
        return this;
    }

    /// <summary>
    ///     Registers a scoped <see cref="PostgreSqlTransactionalSagaStore" /> resolved through
    ///     <see cref="IPostgreSqlTransactionProvider" /> when the application supplies one in the current scope.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     Saga mutations then commit atomically with outbox and inbox rows in the same unit of work. The ambient
    ///     transaction mode follows the shared PostgreSQL defaults. Call
    ///     <see cref="EnableAmbientTransactionProvider(TransactionalWriteMode)" /> to name an explicit mode that
    ///     wins over the shared one. The singleton <see cref="ISagaStore" /> used by the dispatch hook is unchanged.
    /// </remarks>
    public PostgreSqlSagaModuleBuilder EnableAmbientTransactionProvider()
    {
        EnableAmbientTransactionProviderRegistration = true;
        return this;
    }

    /// <summary>
    ///     Registers a scoped <see cref="PostgreSqlTransactionalSagaStore" /> resolved through
    ///     <see cref="IPostgreSqlTransactionProvider" /> when the application supplies one in the current scope.
    /// </summary>
    /// <param name="mode">
    ///     Controls behavior when no ambient transaction is active. An explicitly named mode wins over the shared
    ///     PostgreSQL defaults. Defaults to <see cref="TransactionalWriteMode.RequireActiveTransaction" />.
    /// </param>
    /// <returns>The current builder.</returns>
    public PostgreSqlSagaModuleBuilder EnableAmbientTransactionProvider(
        TransactionalWriteMode mode = TransactionalWriteMode.RequireActiveTransaction)
    {
        EnableAmbientTransactionProviderRegistration = true;
        TransactionalWriteMode = mode;
        AmbientTransactionModeConfigured = true;
        return this;
    }
}
