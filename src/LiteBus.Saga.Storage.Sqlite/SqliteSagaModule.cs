using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Module for registering the SQLite saga store.
/// </summary>
public sealed class SqliteSagaModule : ISagaStorageModule
{
    /// <summary>
    ///     The module builder action supplied at registration time.
    /// </summary>
    private readonly Action<SqliteSagaModuleBuilder> _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteSagaModule" /> class.
    /// </summary>
    /// <param name="builder">The module configuration action.</param>
    public SqliteSagaModule(Action<SqliteSagaModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new SqliteSagaModuleBuilder();
        _builder(moduleBuilder);

        if (moduleBuilder.ConnectionFactory is not null)
        {
            BuildCore(
                configuration,
                moduleBuilder,
                moduleBuilder.ConnectionFactory,
                moduleBuilder.OwnsConnectionFactory,
                moduleBuilder.IsSchemaInitializationEnabled,
                moduleBuilder.TransactionalWriteMode);
            return;
        }

        if (configuration.TryGetContext<SqliteStorageDefaults>(out var sharedDefaults) && sharedDefaults is not null)
        {
            BuildWithSharedDefaults(configuration, moduleBuilder, sharedDefaults);
            return;
        }

        configuration.RegisterCompositionValidation(() =>
        {
            if (!configuration.TryGetContext<SqliteStorageDefaults>(out var lateDefaults) || lateDefaults is null)
            {
                throw new DurableStorageConfigurationException(
                    "A SQLite saga connection must be configured. " +
                    "Call UseConnectionFactory(SqliteConnectionFactory), UseConnectionString(string), " +
                    "UseConnection(SqliteConnection), or UseConnectionOptions(SqliteConnectionOptions), " +
                    "or register shared defaults with liteBus.UseSqliteDefaults(...).");
            }

            BuildWithSharedDefaults(configuration, moduleBuilder, lateDefaults);
        });
    }

    /// <summary>
    ///     Builds the saga store from the shared SQLite defaults.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured SQLite saga module builder.</param>
    /// <param name="sharedDefaults">The shared SQLite defaults.</param>
    private static void BuildWithSharedDefaults(
        IModuleConfiguration configuration,
        SqliteSagaModuleBuilder moduleBuilder,
        SqliteStorageDefaults sharedDefaults)
    {
        ArgumentNullException.ThrowIfNull(sharedDefaults);

        BuildCore(
            configuration,
            moduleBuilder,
            sharedDefaults.ConnectionFactory,
            ownsConnectionFactory: false,
            sharedDefaults.ResolveSchemaInitialization(moduleBuilder.IsSchemaInitializationEnabled),
            moduleBuilder.AmbientTransactionModeConfigured
                ? moduleBuilder.TransactionalWriteMode
                : sharedDefaults.AmbientTransactionMode);
    }

    /// <summary>
    ///     Registers the SQLite saga store and its hosting entries from a resolved connection factory.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured SQLite saga module builder.</param>
    /// <param name="connectionFactory">The connection factory the store uses.</param>
    /// <param name="ownsConnectionFactory">
    ///     <see langword="true" /> when the module created <paramref name="connectionFactory" /> and must dispose it;
    ///     <see langword="false" /> when the application or the shared defaults own it.
    /// </param>
    /// <param name="enableSchemaInitialization">Whether schema initialization startup work is registered.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for the scoped transactional saga store.</param>
    private static void BuildCore(
        IModuleConfiguration configuration,
        SqliteSagaModuleBuilder moduleBuilder,
        SqliteConnectionFactory connectionFactory,
        bool ownsConnectionFactory,
        bool enableSchemaInitialization,
        SqliteTransactionalWriteMode ambientTransactionMode)
    {
        var databaseOwner = new SqliteDatabaseOwner<SqliteSagaModule>(
            connectionFactory,
            ownsConnectionFactory);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteDatabaseOwner<SqliteSagaModule>),
            _ => databaseOwner,
            InstanceLifetime.Singleton));

        if (ownsConnectionFactory && !configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(SqliteConnectionFactory)))
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(
                typeof(SqliteConnectionFactory),
                connectionFactory));
        }

        var registration = new SqliteSagaStoreRegistration(connectionFactory, moduleBuilder.Options);

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(
            typeof(SqliteSagaStoreRegistration),
            registration));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteSagaStore),
            services => CreateSagaStore(services, registration),
            InstanceLifetime.Singleton));

        if (!moduleBuilder.EnableAmbientTransactionProviderRegistration)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(ISagaStore),
                services => CreateSagaStore(services, registration),
                InstanceLifetime.Singleton));
        }

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteSagaSchemaInitializer),
                typeof(SqliteSagaSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(SqliteSagaSchemaInitializer));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteSagaSchemaDiagnosticCheck),
            typeof(SqliteSagaSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(SqliteSagaSchemaDiagnosticCheck),
            SqliteSagaSchemaDiagnosticCheck.CheckName);

        if (moduleBuilder.EnableAmbientTransactionProviderRegistration)
        {
            RegisterAmbientTransactionalSagaStore(configuration, connectionFactory, moduleBuilder, ambientTransactionMode);
        }
    }

    /// <summary>
    ///     Registers the scoped transactional saga store resolved through the ambient SQLite transaction provider,
    ///     bound as <see cref="ISagaStore" /> for the resolving scope. The singleton <see cref="SqliteSagaStore" />
    ///     stays registered under its concrete type and remains the transactional store's internal fallback when no
    ///     ambient transaction is active and the write mode allows immediate commit.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="connectionFactory">The connection factory the fallback store uses.</param>
    /// <param name="moduleBuilder">The configured SQLite saga module builder.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for the scoped transactional saga store.</param>
    private static void RegisterAmbientTransactionalSagaStore(
        IModuleConfiguration configuration,
        SqliteConnectionFactory connectionFactory,
        SqliteSagaModuleBuilder moduleBuilder,
        SqliteTransactionalWriteMode ambientTransactionMode)
    {
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteTransactionalSagaStore),
            services => CreateTransactionalSagaStore(services, connectionFactory, moduleBuilder, ambientTransactionMode),
            InstanceLifetime.Scoped));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ISagaStore),
            services => CreateTransactionalSagaStore(services, connectionFactory, moduleBuilder, ambientTransactionMode),
            InstanceLifetime.Scoped));
    }

    /// <summary>
    ///     Creates the singleton SQLite saga store from the resolved database owner.
    /// </summary>
    /// <param name="services">The provider resolving the store.</param>
    /// <param name="registration">The store registration carrying the configured options.</param>
    /// <returns>The saga store.</returns>
    private static SqliteSagaStore CreateSagaStore(
        IServiceProvider services,
        SqliteSagaStoreRegistration registration)
    {
        return new SqliteSagaStore(
            ((SqliteDatabaseOwner<SqliteSagaModule>) services.GetService(
                typeof(SqliteDatabaseOwner<SqliteSagaModule>))!).ConnectionFactory,
            (IMessageSerializer) services.GetService(
                typeof(IMessageSerializer))!,
            registration.Options,
            services.GetService(typeof(TimeProvider)) as TimeProvider);
    }

    /// <summary>
    ///     Creates the scoped transactional saga store from the ambient provider in the resolving scope.
    /// </summary>
    /// <param name="services">The provider resolving the store.</param>
    /// <param name="connectionFactory">The connection factory the fallback store uses.</param>
    /// <param name="moduleBuilder">The configured SQLite saga module builder.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for the scoped transactional saga store.</param>
    /// <returns>The transactional saga store.</returns>
    private static SqliteTransactionalSagaStore CreateTransactionalSagaStore(
        IServiceProvider services,
        SqliteConnectionFactory connectionFactory,
        SqliteSagaModuleBuilder moduleBuilder,
        SqliteTransactionalWriteMode ambientTransactionMode)
    {
        return new SqliteTransactionalSagaStore(
            connectionFactory,
            services.GetService(typeof(ISqliteTransactionProvider)) as ISqliteTransactionProvider,
            (IMessageSerializer) services.GetService(
                typeof(IMessageSerializer))!,
            moduleBuilder.Options,
            ambientTransactionMode,
            services.GetService(typeof(TimeProvider)) as TimeProvider);
    }

    /// <summary>
    ///     Creates a singleton registration that resolves the module's database owner before returning
    ///     <paramref name="instance" />.
    /// </summary>
    /// <param name="dependencyType">The service type to register.</param>
    /// <param name="instance">The prebuilt service the registration returns.</param>
    /// <returns>A singleton factory registration.</returns>
    /// <remarks>
    ///     Resolving the owner from every store registration makes the container create and capture it the first time
    ///     any of the module's services is used, so disposing the container disposes a connection factory the module
    ///     created. A prebuilt instance registration would not: Microsoft dependency injection never disposes one.
    /// </remarks>
    private static DependencyDescriptor CreateOwnedRegistration(Type dependencyType, object instance)
    {
        return new DependencyDescriptor(
            dependencyType,
            services =>
            {
                _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteSagaModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }
}
