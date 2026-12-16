using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.Sqlite.Exceptions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Module for registering the SQLite outbox store.
/// </summary>
public sealed class SqliteOutboxModule : IOutboxStorageModule, IRequires<OutboxModule>
{
    /// <summary>
    ///     The module builder action supplied at registration time.
    /// </summary>
    private readonly Action<SqliteOutboxModuleBuilder> _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxModule" /> class.
    /// </summary>
    /// <param name="builder">The module configuration action.</param>
    public SqliteOutboxModule(Action<SqliteOutboxModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new SqliteOutboxModuleBuilder();
        _builder(moduleBuilder);

        if (moduleBuilder.ConnectionFactory is not null)
        {
            BuildCore(
                configuration,
                moduleBuilder,
                moduleBuilder.ConnectionFactory,
                moduleBuilder.OwnsConnectionFactory,
                moduleBuilder.EnableSchemaInitialization,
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
                throw new OutboxSqliteStorageConfigurationException(
                    "A SQLite outbox connection factory or connection string must be configured. " +
                    "Call UseConnectionFactory(SqliteConnectionFactory) or UseConnectionString(string), " +
                    "or register shared defaults with liteBus.UseSqliteDefaults(...).");
            }

            BuildWithSharedDefaults(configuration, moduleBuilder, lateDefaults);
        });
    }

    /// <summary>
    ///     Builds the outbox store from the shared SQLite defaults.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured SQLite outbox module builder.</param>
    /// <param name="sharedDefaults">The shared SQLite defaults.</param>
    private static void BuildWithSharedDefaults(
        IModuleConfiguration configuration,
        SqliteOutboxModuleBuilder moduleBuilder,
        SqliteStorageDefaults sharedDefaults)
    {
        ArgumentNullException.ThrowIfNull(sharedDefaults);

        BuildCore(
            configuration,
            moduleBuilder,
            sharedDefaults.ConnectionFactory,
            ownsConnectionFactory: false,
            sharedDefaults.ResolveSchemaInitialization(moduleBuilder.EnableSchemaInitialization),
            moduleBuilder.AmbientTransactionModeConfigured
                ? moduleBuilder.TransactionalWriteMode
                : sharedDefaults.AmbientTransactionMode);
    }

    /// <summary>
    ///     Registers the SQLite outbox store and its hosting entries from a resolved connection factory.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured SQLite outbox module builder.</param>
    /// <param name="connectionFactory">The connection factory the store uses.</param>
    /// <param name="ownsConnectionFactory">
    ///     <see langword="true" /> when the module created <paramref name="connectionFactory" /> and must dispose it;
    ///     <see langword="false" /> when the application or the shared defaults own it.
    /// </param>
    /// <param name="enableSchemaInitialization">Whether schema initialization startup work is registered.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for scoped transactional writers.</param>
    private static void BuildCore(
        IModuleConfiguration configuration,
        SqliteOutboxModuleBuilder moduleBuilder,
        SqliteConnectionFactory connectionFactory,
        bool ownsConnectionFactory,
        bool enableSchemaInitialization,
        SqliteTransactionalWriteMode ambientTransactionMode)
    {
        var databaseOwner = new SqliteDatabaseOwner<SqliteOutboxModule>(
            connectionFactory,
            ownsConnectionFactory);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteDatabaseOwner<SqliteOutboxModule>),
            _ => databaseOwner,
            InstanceLifetime.Singleton));

        if (ownsConnectionFactory && !configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(SqliteConnectionFactory)))
        {
            configuration.DependencyRegistry.Register(
                CreateOwnedRegistration(typeof(SqliteConnectionFactory), connectionFactory));
        }

        var workSignal = new SqliteOutboxWorkSignal();
        SqliteOutboxStore? store = null;
        var storeLock = new object();
        Func<IServiceProvider, SqliteOutboxStore> resolveStore = services =>
        {
            lock (storeLock)
            {
                store ??= new SqliteOutboxStore(
                    connectionFactory,
                    moduleBuilder.Options,
                    workSignal,
                    services.GetService(typeof(TimeProvider)) as TimeProvider);
                return store;
            }
        };

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteOutboxStoreRegistration),
            services =>
            {
                _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteOutboxModule>));
                return new SqliteOutboxStoreRegistration(
                    connectionFactory,
                    moduleBuilder.Options,
                    workSignal,
                    services.GetService(typeof(TimeProvider)) as TimeProvider);
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxStore), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxLeaseStore), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxTargetedLeaseStore), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxStateWriter), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxDeadLetterStore), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxRetentionStore), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxDiagnosticsStore), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxMessageQuery), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxPurgeStore), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxProcessingStore), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxOperationsStore), services => resolveStore(services)));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(SqliteOutboxWorkSignal), workSignal));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxWorkSignal), workSignal));

        configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
            typeof(IUnitOfWorkCommitListener),
            workSignal));

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteOutboxSchemaInitializer),
                typeof(SqliteOutboxSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(SqliteOutboxSchemaInitializer));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteOutboxSchemaDiagnosticCheck),
            typeof(SqliteOutboxSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(typeof(SqliteOutboxSchemaDiagnosticCheck), "outbox.sqlite.schema");

        if (moduleBuilder.EnableAmbientTransactionProviderRegistration)
        {
            RegisterAmbientTransactionalOutbox(configuration, ambientTransactionMode);
        }
    }

    /// <summary>
    ///     Registers scoped transactional outbox services resolved through the ambient SQLite transaction provider.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for scoped transactional writers.</param>
    private static void RegisterAmbientTransactionalOutbox(
        IModuleConfiguration configuration,
        SqliteTransactionalWriteMode ambientTransactionMode)
    {
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteTransactionalOutboxParticipant),
            serviceProvider => new SqliteTransactionalOutboxParticipant(
                (SqliteOutboxStoreRegistration) (serviceProvider.GetService(typeof(SqliteOutboxStoreRegistration)) ?? throw new LiteBusDependencyResolutionException(typeof(SqliteOutboxStoreRegistration))),
                (IOutboxStore) (serviceProvider.GetService(typeof(IOutboxStore)) ?? throw new LiteBusDependencyResolutionException(typeof(IOutboxStore))),
                serviceProvider.GetService(typeof(ISqliteTransactionProvider)) as ISqliteTransactionProvider,
                ambientTransactionMode,
                serviceProvider.GetService(typeof(IOutboxEnvelopeFactory)) as IOutboxEnvelopeFactory),
            InstanceLifetime.Scoped));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransactionalOutbox),
            serviceProvider =>
            {
                _ = (IOutboxEnvelopeFactory) (serviceProvider.GetService(typeof(IOutboxEnvelopeFactory)) ?? throw new LiteBusDependencyResolutionException(typeof(IOutboxEnvelopeFactory)));
                return (SqliteTransactionalOutboxParticipant) (serviceProvider.GetService(typeof(SqliteTransactionalOutboxParticipant)) ?? throw new LiteBusDependencyResolutionException(typeof(SqliteTransactionalOutboxParticipant)));
            },
            InstanceLifetime.Scoped));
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
    ///     created.
    /// </remarks>
    private static DependencyDescriptor CreateOwnedRegistration(Type dependencyType, object instance)
    {
        return new DependencyDescriptor(
            dependencyType,
            services =>
            {
                _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteOutboxModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }

    /// <summary>
    ///     Creates a singleton registration that resolves the module's database owner before delegating to
    ///     <paramref name="factory" />.
    /// </summary>
    /// <param name="dependencyType">The service type to register.</param>
    /// <param name="factory">The factory that creates or returns the service from the resolving provider.</param>
    /// <returns>A singleton factory registration.</returns>
    /// <remarks>
    ///     Resolving the owner from every store registration makes the container create and capture it the first time
    ///     any of the module's services is used, so disposing the container disposes a connection factory the module
    ///     created. The factory receives the resolving provider so the store can resolve an application registered
    ///     <see cref="TimeProvider" /> at first use instead of capturing a clock at composition time.
    /// </remarks>
    private static DependencyDescriptor CreateOwnedRegistration(Type dependencyType, Func<IServiceProvider, object> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        return new DependencyDescriptor(
            dependencyType,
            services =>
            {
                _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteOutboxModule>));
                return factory(services);
            },
            InstanceLifetime.Singleton);
    }
}
