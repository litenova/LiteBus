using System;
using System.Linq;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.Sqlite.Exceptions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Module for registering the SQLite inbox store.
/// </summary>
public sealed class SqliteInboxModule : IInboxStorageModule, IRequires<InboxModule>
{
    /// <summary>
    ///     The module builder action supplied at registration time.
    /// </summary>
    private readonly Action<SqliteInboxModuleBuilder> _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxModule" /> class.
    /// </summary>
    /// <param name="builder">The module configuration action.</param>
    public SqliteInboxModule(Action<SqliteInboxModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new SqliteInboxModuleBuilder();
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
                throw new InboxSqliteStorageConfigurationException(
                    "A SQLite inbox connection factory must be configured. " +
                    "Call UseConnectionFactory(SqliteConnectionFactory), UseConnectionString(string), or UseExistingConnection(SqliteConnection), " +
                    "or register shared defaults with liteBus.UseSqliteDefaults(...).");
            }

            BuildWithSharedDefaults(configuration, moduleBuilder, lateDefaults);
        });
    }

    /// <summary>
    ///     Builds the inbox store from the shared SQLite defaults.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured SQLite inbox module builder.</param>
    /// <param name="sharedDefaults">The shared SQLite defaults.</param>
    private static void BuildWithSharedDefaults(
        IModuleConfiguration configuration,
        SqliteInboxModuleBuilder moduleBuilder,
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
    ///     Registers the SQLite inbox store and its hosting entries from a resolved connection factory.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured SQLite inbox module builder.</param>
    /// <param name="connectionFactory">The connection factory the store uses.</param>
    /// <param name="ownsConnectionFactory">
    ///     <see langword="true" /> when the module created <paramref name="connectionFactory" /> and must dispose it;
    ///     <see langword="false" /> when the application or the shared defaults own it.
    /// </param>
    /// <param name="enableSchemaInitialization">Whether schema initialization startup work is registered.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for scoped transactional writers.</param>
    private static void BuildCore(
        IModuleConfiguration configuration,
        SqliteInboxModuleBuilder moduleBuilder,
        SqliteConnectionFactory connectionFactory,
        bool ownsConnectionFactory,
        bool enableSchemaInitialization,
        SqliteTransactionalWriteMode ambientTransactionMode)
    {
        var databaseOwner = new SqliteDatabaseOwner<SqliteInboxModule>(
            connectionFactory,
            ownsConnectionFactory);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteDatabaseOwner<SqliteInboxModule>),
            _ => databaseOwner,
            InstanceLifetime.Singleton));

        if (ownsConnectionFactory && !configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(SqliteConnectionFactory)))
        {
            configuration.DependencyRegistry.Register(
                CreateOwnedRegistration(typeof(SqliteConnectionFactory), connectionFactory));
        }

        var sqliteWorkSignal = moduleBuilder.Options.UseWorkSignal ? new SqliteInboxWorkSignal() : null;
        var sharedStoreLock = new object();
        SqliteInboxStore? sharedStore = null;
        SqliteInboxStoreRegistration? sharedRegistration = null;

        SqliteInboxStore ResolveSharedStore(IServiceProvider services)
        {
            lock (sharedStoreLock)
            {
                sharedStore ??= new SqliteInboxStore(
                    connectionFactory,
                    moduleBuilder.Options,
                    sqliteWorkSignal,
                    services.GetService(typeof(TimeProvider)) as TimeProvider);
                return sharedStore;
            }
        }

        SqliteInboxStoreRegistration ResolveSharedRegistration(IServiceProvider services)
        {
            lock (sharedStoreLock)
            {
                sharedRegistration ??= new SqliteInboxStoreRegistration(
                    connectionFactory,
                    moduleBuilder.Options,
                    sqliteWorkSignal,
                    services.GetService(typeof(TimeProvider)) as TimeProvider);
                return sharedRegistration;
            }
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteInboxStoreRegistration),
            services =>
            {
                _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteInboxModule>));
                return ResolveSharedRegistration(services);
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(SqliteInboxStore), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(IInboxStore), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(ITransactionalInboxStore), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(IInboxLeaseStore), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(IInboxStateWriter), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(IInboxDeadLetterStore), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(IInboxRetentionStore), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(IInboxDiagnosticsStore), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(IInboxMessageQuery), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(IInboxPurgeStore), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(IInboxProcessingStore), ResolveSharedStore));
        configuration.DependencyRegistry.Register(
            CreateSharedStoreRegistration(typeof(IInboxOperationsStore), ResolveSharedStore));

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteInboxSchemaInitializer),
                typeof(SqliteInboxSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(SqliteInboxSchemaInitializer));
        }

        if (sqliteWorkSignal is not null)
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(SqliteInboxWorkSignal), sqliteWorkSignal));
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxWorkSignal), sqliteWorkSignal));
            configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
                typeof(IUnitOfWorkCommitListener),
                services =>
                {
                    _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteInboxModule>));
                    return sqliteWorkSignal;
                },
                InstanceLifetime.Singleton));
        }
        else
        {
            configuration.DependencyRegistry.Register(
                CreateOwnedRegistration(typeof(IInboxWorkSignal), new InboxPollingWorkSignal()));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteInboxSchemaDiagnosticCheck),
            typeof(SqliteInboxSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(typeof(SqliteInboxSchemaDiagnosticCheck), "inbox.sqlite.schema");

        if (moduleBuilder.EnableAmbientTransactionProviderRegistration)
        {
            RegisterAmbientTransactionalInbox(configuration, ambientTransactionMode);
        }
    }

    /// <summary>
    ///     Registers scoped transactional inbox services resolved through the ambient SQLite transaction provider.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for scoped transactional writers.</param>
    private static void RegisterAmbientTransactionalInbox(
        IModuleConfiguration configuration,
        SqliteTransactionalWriteMode ambientTransactionMode)
    {
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteTransactionalInboxParticipant),
            serviceProvider => new SqliteTransactionalInboxParticipant(
                (SqliteInboxStoreRegistration) (serviceProvider.GetService(typeof(SqliteInboxStoreRegistration)) ?? throw new LiteBusDependencyResolutionException(typeof(SqliteInboxStoreRegistration))),
                (IInboxStore) (serviceProvider.GetService(typeof(IInboxStore)) ?? throw new LiteBusDependencyResolutionException(typeof(IInboxStore))),
                serviceProvider.GetService(typeof(ISqliteTransactionProvider)) as ISqliteTransactionProvider,
                ambientTransactionMode),
            InstanceLifetime.Scoped));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransactionalInbox),
            serviceProvider =>
            {
                var participant = (SqliteTransactionalInboxParticipant) (serviceProvider.GetService(typeof(SqliteTransactionalInboxParticipant)) ?? throw new LiteBusDependencyResolutionException(typeof(SqliteTransactionalInboxParticipant)));

                return new StoreBoundTransactionalInbox(
                    participant.ResolveStore(),
                    (IInboxEnvelopeFactory) (serviceProvider.GetService(typeof(IInboxEnvelopeFactory)) ?? throw new LiteBusDependencyResolutionException(typeof(IInboxEnvelopeFactory))));
            },
            InstanceLifetime.Scoped));
    }

    /// <summary>
    ///     Creates a singleton registration that returns the shared store from <paramref name="resolveStore" />.
    /// </summary>
    /// <param name="dependencyType">The service type to register.</param>
    /// <param name="resolveStore">The factory that returns the one shared store instance for every role.</param>
    /// <returns>A singleton factory registration.</returns>
    /// <remarks>
    ///     Resolving the owner from every store registration makes the container create and capture it the first time
    ///     any of the module's services is used, so disposing the container disposes a connection factory the module
    ///     created. The shared factory resolves <see cref="TimeProvider" /> from the resolving provider, so a host
    ///     supplied clock reaches lease visibility and expiry instead of the system clock.
    /// </remarks>
    private static DependencyDescriptor CreateSharedStoreRegistration(
        Type dependencyType,
        Func<IServiceProvider, SqliteInboxStore> resolveStore)
    {
        ArgumentNullException.ThrowIfNull(dependencyType);
        ArgumentNullException.ThrowIfNull(resolveStore);

        return new DependencyDescriptor(
            dependencyType,
            services =>
            {
                _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteInboxModule>));
                return resolveStore(services);
            },
            InstanceLifetime.Singleton);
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
                _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteInboxModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }
}
