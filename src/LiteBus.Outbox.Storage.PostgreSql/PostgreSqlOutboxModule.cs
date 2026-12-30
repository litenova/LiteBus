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
///     Registers the PostgreSQL outbox store and its schema startup and diagnostic services.
/// </summary>
public sealed class PostgreSqlOutboxModule : IOutboxStorageModule, IRequires<OutboxModule>
{
    private readonly Action<PostgreSqlOutboxModuleBuilder> _builder;

    /// <summary>
    ///     Creates a <see cref="PostgreSqlOutboxModule" /> that applies <paramref name="builder" /> when the module
    ///     builds.
    /// </summary>
    /// <param name="builder">The action that configures the PostgreSQL outbox store.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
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

        var storeHolder = new OutboxStoreHolder(dataSource, moduleBuilder.Options);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlOutboxStoreRegistration),
            services => storeHolder.GetRegistration(services),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxStore), storeHolder));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxLeaseStore), storeHolder));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxTargetedLeaseStore), storeHolder));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxStateWriter), storeHolder));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxDeadLetterStore), storeHolder));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxRetentionStore), storeHolder));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxDiagnosticsStore), storeHolder));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxMessageQuery), storeHolder));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxPurgeStore), storeHolder));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxProcessingStore), storeHolder));

        configuration.DependencyRegistry.Register(CreateOwnedStoreRegistration(typeof(IOutboxOperationsStore), storeHolder));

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
            RegisterAmbientTransactionalOutbox(configuration, moduleBuilder, ambientTransactionMode);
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

    private static void RegisterAmbientTransactionalOutbox(
        IModuleConfiguration configuration,
        PostgreSqlOutboxModuleBuilder moduleBuilder,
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

    /// <summary>
    ///     Creates a singleton store registration that resolves the module data source owner before returning the
    ///     shared store, so every store role interface returns the same instance.
    /// </summary>
    /// <param name="dependencyType">The store role service type to register.</param>
    /// <param name="storeHolder">The holder that creates the shared store on first use.</param>
    /// <returns>A singleton factory registration.</returns>
    /// <remarks>
    ///     The store is created on first resolution instead of at module build, because the composition-time
    ///     <see cref="IModuleConfiguration" /> has no service provider to read a registered
    ///     <see cref="TimeProvider" /> from.
    /// </remarks>
    private static DependencyDescriptor CreateOwnedStoreRegistration(Type dependencyType, OutboxStoreHolder storeHolder)
    {
        return new DependencyDescriptor(
            dependencyType,
            services =>
            {
                _ = services.GetService(typeof(PostgreSqlDataSourceOwner<PostgreSqlOutboxModule>));
                return storeHolder.GetStore(services);
            },
            InstanceLifetime.Singleton);
    }

    /// <summary>
    ///     Lazily creates the singleton outbox store and its registration with the <see cref="TimeProvider" />
    ///     resolved from the application service provider.
    /// </summary>
    /// <remarks>
    ///     The clock is resolved once, on first use, and shared by the store and the registration, so bound
    ///     transactional stores read the same clock as the singleton store.
    /// </remarks>
    private sealed class OutboxStoreHolder
    {
        private readonly NpgsqlDataSource _dataSource;

        private readonly PostgreSqlOutboxStoreOptions _options;

        private readonly object _gate = new();

        private TimeProvider? _timeProvider;

        private bool _clockResolved;

        private PostgreSqlOutboxStore? _store;

        private PostgreSqlOutboxStoreRegistration? _registration;

        /// <summary>
        ///     Creates a holder that lazily creates the shared store and registration from
        ///     <paramref name="dataSource" /> and <paramref name="options" />.
        /// </summary>
        /// <param name="dataSource">The PostgreSQL data source used by the shared store and registration.</param>
        /// <param name="options">The store options used by the shared store and registration.</param>
        /// <exception cref="ArgumentNullException">
        ///     <paramref name="dataSource" /> or <paramref name="options" /> is <see langword="null" />.
        /// </exception>
        public OutboxStoreHolder(NpgsqlDataSource dataSource, PostgreSqlOutboxStoreOptions options)
        {
            ArgumentNullException.ThrowIfNull(dataSource);
            ArgumentNullException.ThrowIfNull(options);

            _dataSource = dataSource;
            _options = options;
        }

        /// <summary>
        ///     Returns the shared outbox store, creating it with the provider clock on first call.
        /// </summary>
        /// <param name="services">The service provider consulted for a <see cref="TimeProvider" />.</param>
        /// <returns>The singleton store.</returns>
        public PostgreSqlOutboxStore GetStore(IServiceProvider services)
        {
            ArgumentNullException.ThrowIfNull(services);

            lock (_gate)
            {
                _store ??= new PostgreSqlOutboxStore(_dataSource, _options, ResolveClock(services));
                return _store;
            }
        }

        /// <summary>
        ///     Returns the shared outbox store registration, creating it with the provider clock on first call.
        /// </summary>
        /// <param name="services">The service provider consulted for a <see cref="TimeProvider" />.</param>
        /// <returns>The singleton registration.</returns>
        public PostgreSqlOutboxStoreRegistration GetRegistration(IServiceProvider services)
        {
            ArgumentNullException.ThrowIfNull(services);

            lock (_gate)
            {
                _registration ??= new PostgreSqlOutboxStoreRegistration(_dataSource, _options, ResolveClock(services));
                return _registration;
            }
        }

        private TimeProvider? ResolveClock(IServiceProvider services)
        {
            if (!_clockResolved)
            {
                _timeProvider = services.GetService(typeof(TimeProvider)) as TimeProvider;
                _clockResolved = true;
            }

            return _timeProvider;
        }
    }
}
