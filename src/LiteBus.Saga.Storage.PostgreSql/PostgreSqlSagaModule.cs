using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     Module for registering the PostgreSQL saga store.
/// </summary>
public sealed class PostgreSqlSagaModule : ISagaStorageModule
{
    /// <summary>
    ///     The module builder action supplied at registration time.
    /// </summary>
    private readonly Action<PostgreSqlSagaModuleBuilder> _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlSagaModule" /> class.
    /// </summary>
    /// <param name="builder">The module configuration action.</param>
    public PostgreSqlSagaModule(Action<PostgreSqlSagaModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new PostgreSqlSagaModuleBuilder();
        _builder(moduleBuilder);

        if (moduleBuilder.DataSource is not null)
        {
            BuildCore(
                configuration,
                moduleBuilder,
                moduleBuilder.DataSource,
                moduleBuilder.OwnsDataSource,
                moduleBuilder.IsSchemaInitializationEnabled,
                moduleBuilder.TransactionalWriteMode);
            return;
        }

        if (configuration.TryGetContext<PostgreSqlStorageDefaults>(out var sharedDefaults) && sharedDefaults is not null)
        {
            BuildWithSharedDefaults(configuration, moduleBuilder, sharedDefaults);
            return;
        }

        configuration.RegisterCompositionValidation(() =>
        {
            if (!configuration.TryGetContext<PostgreSqlStorageDefaults>(out var lateDefaults) || lateDefaults is null)
            {
                throw new DurableStorageConfigurationException(
                    "A PostgreSQL saga data source must be configured. " +
                    "Call UseDataSource(NpgsqlDataSource) or UseConnectionString(string), " +
                    "or register shared defaults with liteBus.UsePostgreSqlDefaults(...).");
            }

            BuildWithSharedDefaults(configuration, moduleBuilder, lateDefaults);
        });
    }

    /// <summary>
    ///     Builds the saga store from the shared PostgreSQL defaults.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured PostgreSQL saga module builder.</param>
    /// <param name="sharedDefaults">The shared PostgreSQL defaults.</param>
    private static void BuildWithSharedDefaults(
        IModuleConfiguration configuration,
        PostgreSqlSagaModuleBuilder moduleBuilder,
        PostgreSqlStorageDefaults sharedDefaults)
    {
        ArgumentNullException.ThrowIfNull(sharedDefaults);

        BuildCore(
            configuration,
            moduleBuilder,
            sharedDefaults.DataSource,
            ownsDataSource: false,
            sharedDefaults.ResolveSchemaInitialization(moduleBuilder.IsSchemaInitializationEnabled),
            moduleBuilder.AmbientTransactionModeConfigured
                ? moduleBuilder.TransactionalWriteMode
                : sharedDefaults.AmbientTransactionMode);
    }

    /// <summary>
    ///     Registers the PostgreSQL saga store and its hosting entries from a resolved data source.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured PostgreSQL saga module builder.</param>
    /// <param name="dataSource">The data source the store uses.</param>
    /// <param name="ownsDataSource">
    ///     <see langword="true" /> when the module created <paramref name="dataSource" /> and must dispose it;
    ///     <see langword="false" /> when the application or the shared defaults own it.
    /// </param>
    /// <param name="enableSchemaInitialization">Whether schema initialization startup work is registered.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for the scoped transactional saga store.</param>
    private static void BuildCore(
        IModuleConfiguration configuration,
        PostgreSqlSagaModuleBuilder moduleBuilder,
        NpgsqlDataSource dataSource,
        bool ownsDataSource,
        bool enableSchemaInitialization,
        TransactionalWriteMode ambientTransactionMode)
    {
        var dataSourceOwner = new PostgreSqlDataSourceOwner<PostgreSqlSagaModule>(dataSource, ownsDataSource);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlDataSourceOwner<PostgreSqlSagaModule>),
            _ => dataSourceOwner,
            InstanceLifetime.Singleton));

        if (ownsDataSource && !configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(NpgsqlDataSource)))
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(NpgsqlDataSource), dataSource));
        }

        var registration = new PostgreSqlSagaStoreRegistration(dataSource, moduleBuilder.Options);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlSagaStoreRegistration),
            registration));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlSagaStore),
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
                typeof(PostgreSqlSagaSchemaInitializer),
                typeof(PostgreSqlSagaSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(PostgreSqlSagaSchemaInitializer));
        }

        if (moduleBuilder.EnableAmbientTransactionProviderRegistration)
        {
            RegisterAmbientTransactionalSagaStore(configuration, dataSource, moduleBuilder, ambientTransactionMode);
        }
    }

    /// <summary>
    ///     Registers the scoped transactional saga store resolved through the ambient PostgreSQL transaction provider,
    ///     bound as <see cref="ISagaStore" /> for the resolving scope. The singleton <see cref="PostgreSqlSagaStore" />
    ///     stays registered under its concrete type and remains the transactional store's internal fallback when no
    ///     ambient transaction is active and the write mode allows immediate commit.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="dataSource">The data source the fallback store uses.</param>
    /// <param name="moduleBuilder">The configured PostgreSQL saga module builder.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for the scoped transactional saga store.</param>
    private static void RegisterAmbientTransactionalSagaStore(
        IModuleConfiguration configuration,
        NpgsqlDataSource dataSource,
        PostgreSqlSagaModuleBuilder moduleBuilder,
        TransactionalWriteMode ambientTransactionMode)
    {
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlTransactionalSagaStore),
            services => CreateTransactionalSagaStore(services, dataSource, moduleBuilder, ambientTransactionMode),
            InstanceLifetime.Scoped));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ISagaStore),
            services => CreateTransactionalSagaStore(services, dataSource, moduleBuilder, ambientTransactionMode),
            InstanceLifetime.Scoped));
    }

    /// <summary>
    ///     Creates the singleton PostgreSQL saga store from the resolved data source owner.
    /// </summary>
    /// <param name="services">The provider resolving the store.</param>
    /// <param name="registration">The store registration carrying the configured options.</param>
    /// <returns>The saga store.</returns>
    private static PostgreSqlSagaStore CreateSagaStore(
        IServiceProvider services,
        PostgreSqlSagaStoreRegistration registration)
    {
        return new PostgreSqlSagaStore(
            ((PostgreSqlDataSourceOwner<PostgreSqlSagaModule>) services.GetService(
                typeof(PostgreSqlDataSourceOwner<PostgreSqlSagaModule>))!).DataSource,
            (IMessageSerializer) services.GetService(
                typeof(IMessageSerializer))!,
            registration.Options,
            services.GetService(typeof(TimeProvider)) as TimeProvider);
    }

    /// <summary>
    ///     Creates the scoped transactional saga store from the ambient provider in the resolving scope.
    /// </summary>
    /// <param name="services">The provider resolving the store.</param>
    /// <param name="dataSource">The data source the fallback store uses.</param>
    /// <param name="moduleBuilder">The configured PostgreSQL saga module builder.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for the scoped transactional saga store.</param>
    /// <returns>The transactional saga store.</returns>
    private static PostgreSqlTransactionalSagaStore CreateTransactionalSagaStore(
        IServiceProvider services,
        NpgsqlDataSource dataSource,
        PostgreSqlSagaModuleBuilder moduleBuilder,
        TransactionalWriteMode ambientTransactionMode)
    {
        return new PostgreSqlTransactionalSagaStore(
            dataSource,
            services.GetService(typeof(IPostgreSqlTransactionProvider)) as IPostgreSqlTransactionProvider,
            (IMessageSerializer) services.GetService(
                typeof(IMessageSerializer))!,
            moduleBuilder.Options,
            ambientTransactionMode,
            services.GetService(typeof(TimeProvider)) as TimeProvider);
    }

    /// <summary>
    ///     Creates a singleton registration that resolves the module's data source owner before returning
    ///     <paramref name="instance" />.
    /// </summary>
    /// <param name="dependencyType">The service type to register.</param>
    /// <param name="instance">The prebuilt service the registration returns.</param>
    /// <returns>A singleton factory registration.</returns>
    /// <remarks>
    ///     Resolving the owner from every store registration makes the container create and capture it the first time
    ///     any of the module's services is used, so disposing the container disposes a data source the module created.
    ///     A prebuilt instance registration would not: Microsoft dependency injection never disposes one.
    /// </remarks>
    private static DependencyDescriptor CreateOwnedRegistration(Type dependencyType, object instance)
    {
        return new DependencyDescriptor(
            dependencyType,
            services =>
            {
                _ = services.GetService(typeof(PostgreSqlDataSourceOwner<PostgreSqlSagaModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }
}
