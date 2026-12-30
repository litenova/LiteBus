using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.Outbox.Storage.PostgreSql;

/// <summary>
///     Configures the PostgreSQL outbox store module.
/// </summary>
/// <example>
///     Register with an existing data source:
///     <code>
///         var dataSource = NpgsqlDataSource.Create(connectionString);
///
///         liteBus.AddPostgreSqlOutboxStorage(postgres =>
///         {
///             postgres.UseDataSource(dataSource);
///             postgres.UseOptions(new PostgreSqlOutboxStoreOptions { SchemaName = "app" });
///         });
///     </code>
///     Register with a connection string when the module should own the created data source:
///     <code>
///         liteBus.AddPostgreSqlOutboxStorage(postgres =>
///         {
///             postgres.UseConnectionString(configuration.GetConnectionString("OrdersDb")!);
///             postgres.EnsureSchemaCreationOnStartup();
///         });
///     </code>
/// </example>
public sealed class PostgreSqlOutboxModuleBuilder
{
    /// <summary>
    ///     PostgreSQL data source used by the store.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> until <see cref="UseDataSource(NpgsqlDataSource)" /> or
    ///     <see cref="UseConnectionString(string)" /> is called.
    /// </value>
    public NpgsqlDataSource? DataSource { get; private set; }

    /// <summary>
    ///     Whether this builder created the data source and the module registers it for container disposal.
    /// </summary>
    internal bool OwnsDataSource { get; private set; }

    /// <summary>
    ///     PostgreSQL store options applied when the module builds.
    /// </summary>
    /// <value>Default is a new <see cref="PostgreSqlOutboxStoreOptions" /> instance.</value>
    public PostgreSqlOutboxStoreOptions Options { get; private set; } = new();

    /// <summary>
    ///     Whether <see cref="PostgreSqlOutboxSchemaInitializer" /> is registered.
    /// </summary>
    /// <value>Default is <see langword="true" />.</value>
    public bool EnableSchemaInitialization { get; private set; } = true;

    /// <summary>
    ///     Whether scoped <see cref="ITransactionalOutbox" /> is registered through the ambient PostgreSQL
    ///     transaction provider.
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
    ///     Factory that registers a custom scoped transactional outbox writer.
    /// </summary>
    /// <remarks>
    ///     Companion writer packages set this through their own builder extension instead of adding public API here.
    ///     When set, <see cref="PostgreSqlOutboxModule" /> registers the factory result as scoped
    ///     <see cref="ITransactionalOutbox" />. It cannot be combined with
    ///     <see cref="EnableAmbientTransactionProvider(TransactionalWriteMode)" />.
    /// </remarks>
    internal Func<IServiceProvider, ITransactionalOutbox>? TransactionalOutboxFactory { get; set; }

    /// <summary>
    ///     Factory that registers a scoped domain event harvester for the session a companion package reads.
    /// </summary>
    /// <remarks>
    ///     Companion packages, such as the Marten outbox storage, set this through their own builder extension. When
    ///     set, <see cref="PostgreSqlOutboxModule" /> adds the factory result to the scoped
    ///     <see cref="IDomainEventHarvester" /> collection.
    /// </remarks>
    internal Func<IServiceProvider, IDomainEventHarvester>? DomainEventHarvesterFactory { get; set; }

    /// <summary>
    ///     Stops registration of the outbox schema initializer startup task.
    /// </summary>
    /// <returns>The current builder.</returns>
    public PostgreSqlOutboxModuleBuilder DisableSchemaInitialization()
    {
        EnableSchemaInitialization = false;
        return this;
    }

    /// <summary>
    ///     Sets an existing PostgreSQL data source used by the store.
    /// </summary>
    /// <param name="dataSource">A data source owned by the application.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     Use this overload when the application already builds and disposes an <see cref="NpgsqlDataSource" />.
    ///     The outbox module does not dispose data sources supplied through this method.
    /// </remarks>
    public PostgreSqlOutboxModuleBuilder UseDataSource(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        DataSource = dataSource;
        OwnsDataSource = false;
        return this;
    }

    /// <summary>
    ///     Creates a PostgreSQL data source from a connection string and uses it for the outbox store.
    /// </summary>
    /// <param name="connectionString">
    ///     A PostgreSQL connection string, for example
    ///     <c>Host=localhost;Database=orders;Username=app;Password=secret</c>.
    /// </param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentException"><paramref name="connectionString" /> is null or whitespace.</exception>
    /// <remarks>
    ///     The module registers the created <see cref="NpgsqlDataSource" /> with the dependency injection container so
    ///     it can be disposed on application shutdown. When inbox and outbox share one database, create one
    ///     <see cref="NpgsqlDataSource" /> and pass it to both stores with <see cref="UseDataSource(NpgsqlDataSource)" />.
    /// </remarks>
    public PostgreSqlOutboxModuleBuilder UseConnectionString(string connectionString)
    {
        DataSource = PostgreSqlDataSourceFactory.CreateFromConnectionString(connectionString);
        OwnsDataSource = true;
        return this;
    }

    /// <summary>
    ///     Replaces the PostgreSQL store options.
    /// </summary>
    /// <param name="options">The store options.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public PostgreSqlOutboxModuleBuilder UseOptions(PostgreSqlOutboxStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        Options = options;
        return this;
    }

    /// <summary>
    ///     Enables automatic outbox schema creation or upgrade when the generic host starts.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     Schema bootstrap runs through <see cref="PostgreSqlOutboxSchemaInitializer" /> when
    ///     <see cref="EnableSchemaInitialization" /> is enabled.
    /// </remarks>
    public PostgreSqlOutboxModuleBuilder EnsureSchemaCreationOnStartup()
    {
        Options = Options with { EnsureSchemaCreationOnStartup = true };
        return this;
    }

    /// <summary>
    ///     Registers scoped <see cref="LiteBus.Outbox.Abstractions.ITransactionalOutbox" /> resolved through
    ///     <see cref="IPostgreSqlTransactionProvider" /> when the application supplies one in the current scope.
    /// </summary>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The ambient transaction mode follows the shared PostgreSQL defaults. Call
    ///     <see cref="EnableAmbientTransactionProvider(TransactionalWriteMode)" /> to name an explicit mode that
    ///     wins over the shared one.
    /// </remarks>
    public PostgreSqlOutboxModuleBuilder EnableAmbientTransactionProvider()
    {
        EnableAmbientTransactionProviderRegistration = true;
        return this;
    }

    /// <summary>
    ///     Registers scoped <see cref="LiteBus.Outbox.Abstractions.ITransactionalOutbox" /> resolved through
    ///     <see cref="IPostgreSqlTransactionProvider" /> when the application supplies one in the current scope.
    /// </summary>
    /// <param name="mode">
    ///     Controls behavior when no ambient transaction is active. An explicitly named mode wins over the shared
    ///     PostgreSQL defaults. Defaults to <see cref="TransactionalWriteMode.RequireActiveTransaction" />.
    /// </param>
    /// <returns>The current builder.</returns>
    /// <remarks>
    ///     The application owns the transaction and every writer joins it through
    ///     <see cref="IPostgreSqlTransactionProvider" />. <see cref="ITransactionalOutbox" /> binds its store when it
    ///     is resolved, so under <see cref="TransactionalWriteMode.RequireActiveTransaction" /> a handler that injects
    ///     it with no active unit of work fails at injection instead of committing an outbox row on its own connection.
    ///     Do not hand-write inserts against the outbox table: LiteBus creates, versions, and validates its schema.
    /// </remarks>
    public PostgreSqlOutboxModuleBuilder EnableAmbientTransactionProvider(
        TransactionalWriteMode mode = TransactionalWriteMode.RequireActiveTransaction)
    {
        EnableAmbientTransactionProviderRegistration = true;
        TransactionalWriteMode = mode;
        AmbientTransactionModeConfigured = true;
        return this;
    }
}
