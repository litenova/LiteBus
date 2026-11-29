using System;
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

        if (moduleBuilder.ConnectionFactory is null)
        {
            throw new OutboxSqliteStorageConfigurationException(
                "A SQLite outbox connection factory or connection string must be configured. " +
                "Call UseConnectionFactory(SqliteConnectionFactory) or UseConnectionString(string).");
        }

        var databaseOwner = new SqliteDatabaseOwner<SqliteOutboxModule>(
            moduleBuilder.ConnectionFactory,
            moduleBuilder.OwnsConnectionFactory);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteDatabaseOwner<SqliteOutboxModule>),
            _ => databaseOwner,
            InstanceLifetime.Singleton));

        if (moduleBuilder.OwnsConnectionFactory)
        {
            configuration.DependencyRegistry.Register(
                CreateOwnedRegistration(typeof(SqliteConnectionFactory), moduleBuilder.ConnectionFactory));
        }

        var workSignal = new SqliteOutboxWorkSignal();
        var store = new SqliteOutboxStore(moduleBuilder.ConnectionFactory, moduleBuilder.Options, workSignal);
        var registration = new SqliteOutboxStoreRegistration(moduleBuilder.ConnectionFactory, moduleBuilder.Options, workSignal);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteOutboxStoreRegistration),
            registration));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxStore), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxLeaseStore), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxTargetedLeaseStore), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxStateWriter), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxDeadLetterStore), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxRetentionStore), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxDiagnosticsStore), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxMessageQuery), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxPurgeStore), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxProcessingStore), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxOperationsStore), store));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(SqliteOutboxWorkSignal), workSignal));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxWorkSignal), workSignal));

        configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
            typeof(IUnitOfWorkCommitListener),
            workSignal));

        if (moduleBuilder.EnableSchemaInitialization)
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
            RegisterAmbientTransactionalOutbox(configuration, moduleBuilder);
        }
    }

    /// <summary>
    ///     Registers scoped transactional outbox services resolved through the ambient SQLite transaction provider.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured SQLite outbox module builder.</param>
    private static void RegisterAmbientTransactionalOutbox(
        IModuleConfiguration configuration,
        SqliteOutboxModuleBuilder moduleBuilder)
    {
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteTransactionalOutboxParticipant),
            serviceProvider => new SqliteTransactionalOutboxParticipant(
                (SqliteOutboxStoreRegistration) (serviceProvider.GetService(typeof(SqliteOutboxStoreRegistration)) ?? throw new LiteBusDependencyResolutionException(typeof(SqliteOutboxStoreRegistration))),
                (IOutboxStore) (serviceProvider.GetService(typeof(IOutboxStore)) ?? throw new LiteBusDependencyResolutionException(typeof(IOutboxStore))),
                serviceProvider.GetService(typeof(ISqliteTransactionProvider)) as ISqliteTransactionProvider,
                moduleBuilder.TransactionalWriteMode,
                serviceProvider.GetService(typeof(IOutboxEnvelopeFactory)) as IOutboxEnvelopeFactory),
            InstanceLifetime.Scoped));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransactionalOutbox),
            serviceProvider =>
            {
                var participant = (SqliteTransactionalOutboxParticipant) (serviceProvider.GetService(typeof(SqliteTransactionalOutboxParticipant)) ?? throw new LiteBusDependencyResolutionException(typeof(SqliteTransactionalOutboxParticipant)));

                return new StoreBoundTransactionalOutbox(
                    participant.ResolveStore(),
                    (IOutboxEnvelopeFactory) (serviceProvider.GetService(typeof(IOutboxEnvelopeFactory)) ?? throw new LiteBusDependencyResolutionException(typeof(IOutboxEnvelopeFactory))));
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
}
