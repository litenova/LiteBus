using System;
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

        if (moduleBuilder.ConnectionFactory is null)
        {
            throw new InboxSqliteStorageConfigurationException(
                "A SQLite inbox connection factory must be configured. " +
                "Call UseConnectionFactory(SqliteConnectionFactory), UseConnectionString(string), or UseExistingConnection(SqliteConnection).");
        }

        var databaseOwner = new SqliteDatabaseOwner<SqliteInboxModule>(
            moduleBuilder.ConnectionFactory,
            moduleBuilder.OwnsConnectionFactory);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteDatabaseOwner<SqliteInboxModule>),
            _ => databaseOwner,
            InstanceLifetime.Singleton));

        if (moduleBuilder.OwnsConnectionFactory)
        {
            configuration.DependencyRegistry.Register(
                CreateOwnedRegistration(typeof(SqliteConnectionFactory), moduleBuilder.ConnectionFactory));
        }

        var sqliteWorkSignal = moduleBuilder.Options.UseWorkSignal ? new SqliteInboxWorkSignal() : null;
        var store = new SqliteInboxStore(moduleBuilder.ConnectionFactory, moduleBuilder.Options, sqliteWorkSignal);
        var registration = new SqliteInboxStoreRegistration(moduleBuilder.ConnectionFactory, moduleBuilder.Options, sqliteWorkSignal);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteInboxStoreRegistration),
            registration));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(SqliteInboxStore), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxStore), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(ITransactionalInboxStore), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxLeaseStore), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxStateWriter), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxDeadLetterStore), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxRetentionStore), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxDiagnosticsStore), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxMessageQuery), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxPurgeStore), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxProcessingStore), store));
        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxOperationsStore), store));

        if (moduleBuilder.EnableSchemaInitialization)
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
            RegisterAmbientTransactionalInbox(configuration, moduleBuilder);
        }
    }

    /// <summary>
    ///     Registers scoped transactional inbox services resolved through the ambient SQLite transaction provider.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured SQLite inbox module builder.</param>
    private static void RegisterAmbientTransactionalInbox(
        IModuleConfiguration configuration,
        SqliteInboxModuleBuilder moduleBuilder)
    {
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteTransactionalInboxParticipant),
            serviceProvider => new SqliteTransactionalInboxParticipant(
                (SqliteInboxStoreRegistration) (serviceProvider.GetService(typeof(SqliteInboxStoreRegistration)) ?? throw new LiteBusDependencyResolutionException(typeof(SqliteInboxStoreRegistration))),
                (IInboxStore) (serviceProvider.GetService(typeof(IInboxStore)) ?? throw new LiteBusDependencyResolutionException(typeof(IInboxStore))),
                serviceProvider.GetService(typeof(ISqliteTransactionProvider)) as ISqliteTransactionProvider,
                moduleBuilder.TransactionalWriteMode),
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
