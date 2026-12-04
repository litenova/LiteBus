using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.PostgreSql.Exceptions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Storage.PostgreSql;
using LiteBus.Runtime.Abstractions.Exceptions;
using Npgsql;

namespace LiteBus.Outbox.Storage.PostgreSql;

/// <summary>
///     Module for registering the PostgreSQL outbox store.
/// </summary>
public sealed class PostgreSqlOutboxModule : IOutboxStorageModule, IRequires<OutboxModule>
{
    /// <summary>
    ///     The module builder action supplied at registration time.
    /// </summary>
    private readonly Action<PostgreSqlOutboxModuleBuilder> _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlOutboxModule" /> class.
    /// </summary>
    /// <param name="builder">The module configuration action.</param>
    public PostgreSqlOutboxModule(Action<PostgreSqlOutboxModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new PostgreSqlOutboxModuleBuilder();
        _builder(moduleBuilder);

        if (moduleBuilder.DataSource is not null)
        {
            BuildCore(
                configuration,
                moduleBuilder,
                moduleBuilder.DataSource,
                moduleBuilder.OwnsDataSource,
                moduleBuilder.EnableSchemaInitialization,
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
                throw new OutboxPostgreSqlStorageConfigurationException(
                    "A PostgreSQL outbox data source must be configured. " +
                    "Call UseDataSource(NpgsqlDataSource) or UseConnectionString(string), " +
                    "or register shared defaults with liteBus.UsePostgreSqlDefaults(...).");
            }

            BuildWithSharedDefaults(configuration, moduleBuilder, lateDefaults);
        });
    }

    /// <summary>
    ///     Builds the outbox store from the shared PostgreSQL defaults.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured PostgreSQL outbox module builder.</param>
    /// <param name="sharedDefaults">The shared PostgreSQL defaults.</param>
    private static void BuildWithSharedDefaults(
        IModuleConfiguration configuration,
        PostgreSqlOutboxModuleBuilder moduleBuilder,
        PostgreSqlStorageDefaults sharedDefaults)
    {
        ArgumentNullException.ThrowIfNull(sharedDefaults);

        BuildCore(
            configuration,
            moduleBuilder,
            sharedDefaults.DataSource,
            ownsDataSource: false,
            sharedDefaults.ResolveSchemaInitialization(moduleBuilder.EnableSchemaInitialization),
            moduleBuilder.AmbientTransactionModeConfigured
                ? moduleBuilder.TransactionalWriteMode
                : sharedDefaults.AmbientTransactionMode);
    }

    /// <summary>
    ///     Registers the PostgreSQL outbox store and its hosting entries from a resolved data source.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured PostgreSQL outbox module builder.</param>
    /// <param name="dataSource">The data source the store uses.</param>
    /// <param name="ownsDataSource">
    ///     <see langword="true" /> when the module created <paramref name="dataSource" /> and must dispose it;
    ///     <see langword="false" /> when the application or the shared defaults own it.
    /// </param>
    /// <param name="enableSchemaInitialization">Whether schema initialization startup work is registered.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for scoped transactional writers.</param>
    private static void BuildCore(
        IModuleConfiguration configuration,
        PostgreSqlOutboxModuleBuilder moduleBuilder,
        NpgsqlDataSource dataSource,
        bool ownsDataSource,
        bool enableSchemaInitialization,
        TransactionalWriteMode ambientTransactionMode)
    {
        var dataSourceOwner = new PostgreSqlDataSourceOwner<PostgreSqlOutboxModule>(dataSource, ownsDataSource);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlDataSourceOwner<PostgreSqlOutboxModule>),
            _ => dataSourceOwner,
            InstanceLifetime.Singleton));

        if (ownsDataSource && !configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(NpgsqlDataSource)))
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(NpgsqlDataSource), dataSource));
        }

        var store = new PostgreSqlOutboxStore(dataSource, moduleBuilder.Options);
        var registration = new PostgreSqlOutboxStoreRegistration(dataSource, moduleBuilder.Options);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlOutboxStoreRegistration),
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

        var workSignal = moduleBuilder.Options.UseListenNotify
            ? (IOutboxWorkSignal) new PostgreSqlOutboxWorkSignal(dataSource)
            : new OutboxPollingWorkSignal();

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IOutboxWorkSignal), workSignal));

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(PostgreSqlOutboxSchemaInitializer),
                typeof(PostgreSqlOutboxSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(PostgreSqlOutboxSchemaInitializer));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlOutboxSchemaDiagnosticCheck),
            typeof(PostgreSqlOutboxSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(typeof(PostgreSqlOutboxSchemaDiagnosticCheck), "outbox.postgresql.schema");

        if (moduleBuilder.EnableAmbientTransactionProviderRegistration && moduleBuilder.TransactionalOutboxFactory is not null)
        {
            throw new OutboxPostgreSqlStorageConfigurationException(
                "EnableAmbientTransactionProvider() and UseMartenTransactionalOutbox() both register ITransactionalOutbox. " +
                "Call only one of them: the ambient provider when the application owns the transaction, or the Marten queued writer when one Marten session serves reads and writes.");
        }

        if (moduleBuilder.EnableAmbientTransactionProviderRegistration)
        {
            RegisterAmbientTransactionalOutbox(configuration, moduleBuilder, store, ambientTransactionMode);
        }

        if (moduleBuilder.TransactionalOutboxFactory is { } transactionalOutboxFactory)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(ITransactionalOutbox),
                transactionalOutboxFactory,
                InstanceLifetime.Scoped));
        }

        if (moduleBuilder.DomainEventHarvesterFactory is { } domainEventHarvesterFactory)
        {
            configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
                typeof(IDomainEventHarvester),
                domainEventHarvesterFactory,
                InstanceLifetime.Scoped));
        }
    }

    /// <summary>
    ///     Registers scoped transactional outbox services resolved through the ambient PostgreSQL transaction provider.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured PostgreSQL outbox module builder.</param>
    /// <param name="store">The singleton outbox store registered for processors and auto-commit enqueue.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for scoped transactional writers.</param>
    private static void RegisterAmbientTransactionalOutbox(
        IModuleConfiguration configuration,
        PostgreSqlOutboxModuleBuilder moduleBuilder,
        PostgreSqlOutboxStore store,
        TransactionalWriteMode ambientTransactionMode)
    {
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlTransactionalOutboxParticipant),
            serviceProvider => new PostgreSqlTransactionalOutboxParticipant(
                (PostgreSqlOutboxStoreRegistration) (serviceProvider.GetService(typeof(PostgreSqlOutboxStoreRegistration)) ?? throw new LiteBusDependencyResolutionException(typeof(PostgreSqlOutboxStoreRegistration))),
                (IOutboxStore) (serviceProvider.GetService(typeof(IOutboxStore)) ?? throw new LiteBusDependencyResolutionException(typeof(IOutboxStore))),
                serviceProvider.GetService(typeof(IPostgreSqlTransactionProvider)) as IPostgreSqlTransactionProvider,
                ambientTransactionMode),
            InstanceLifetime.Scoped));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransactionalOutbox),
            serviceProvider =>
            {
                var participant = (PostgreSqlTransactionalOutboxParticipant) (serviceProvider.GetService(typeof(PostgreSqlTransactionalOutboxParticipant)) ?? throw new LiteBusDependencyResolutionException(typeof(PostgreSqlTransactionalOutboxParticipant)));

                return new StoreBoundTransactionalOutbox(
                    participant.ResolveStore(),
                    (IOutboxEnvelopeFactory) (serviceProvider.GetService(typeof(IOutboxEnvelopeFactory)) ?? throw new LiteBusDependencyResolutionException(typeof(IOutboxEnvelopeFactory))));
            },
            InstanceLifetime.Scoped));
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
                _ = services.GetService(typeof(PostgreSqlDataSourceOwner<PostgreSqlOutboxModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }
}
