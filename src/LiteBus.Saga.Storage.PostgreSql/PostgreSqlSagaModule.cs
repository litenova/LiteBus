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
///     Registers the PostgreSQL saga store and, when configured, its schema startup task and ambient
///     transactional registration.
/// </summary>
public sealed class PostgreSqlSagaModule : ISagaStorageModule
{
    private readonly Action<PostgreSqlSagaModuleBuilder> _builder;

    /// <summary>
    ///     Creates a <see cref="PostgreSqlSagaModule" /> that applies <paramref name="builder" /> when the module
    ///     builds.
    /// </summary>
    /// <param name="builder">The action that configures the PostgreSQL saga store.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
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
