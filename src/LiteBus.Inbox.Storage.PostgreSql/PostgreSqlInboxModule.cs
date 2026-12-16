using System;
using System.Linq;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.PostgreSql.Exceptions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Storage.PostgreSql;
using LiteBus.Runtime.Abstractions.Exceptions;
using Npgsql;

namespace LiteBus.Inbox.Storage.PostgreSql;

/// <summary>
///     Module for registering the PostgreSQL inbox store.
/// </summary>
public sealed class PostgreSqlInboxModule : IInboxStorageModule, IRequires<InboxModule>
{
    /// <summary>
    ///     The module builder action supplied at registration time.
    /// </summary>
    private readonly Action<PostgreSqlInboxModuleBuilder> _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlInboxModule" /> class.
    /// </summary>
    /// <param name="builder">The module configuration action.</param>
    public PostgreSqlInboxModule(Action<PostgreSqlInboxModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new PostgreSqlInboxModuleBuilder();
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
                throw new InboxPostgreSqlStorageConfigurationException(
                    "A PostgreSQL inbox data source must be configured. " +
                    "Call UseDataSource(NpgsqlDataSource) or UseConnectionString(string), " +
                    "or register shared defaults with liteBus.UsePostgreSqlDefaults(...).");
            }

            BuildWithSharedDefaults(configuration, moduleBuilder, lateDefaults);
        });
    }

    /// <summary>
    ///     Builds the inbox store from the shared PostgreSQL defaults.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured PostgreSQL inbox module builder.</param>
    /// <param name="sharedDefaults">The shared PostgreSQL defaults.</param>
    private static void BuildWithSharedDefaults(
        IModuleConfiguration configuration,
        PostgreSqlInboxModuleBuilder moduleBuilder,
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
    ///     Registers the PostgreSQL inbox store and its hosting entries from a resolved data source.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured PostgreSQL inbox module builder.</param>
    /// <param name="dataSource">The data source the store uses.</param>
    /// <param name="ownsDataSource">
    ///     <see langword="true" /> when the module created <paramref name="dataSource" /> and must dispose it;
    ///     <see langword="false" /> when the application or the shared defaults own it.
    /// </param>
    /// <param name="enableSchemaInitialization">Whether schema initialization startup work is registered.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for scoped transactional writers.</param>
    private static void BuildCore(
        IModuleConfiguration configuration,
        PostgreSqlInboxModuleBuilder moduleBuilder,
        NpgsqlDataSource dataSource,
        bool ownsDataSource,
        bool enableSchemaInitialization,
        TransactionalWriteMode ambientTransactionMode)
    {
        var dataSourceOwner = new PostgreSqlDataSourceOwner<PostgreSqlInboxModule>(dataSource, ownsDataSource);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlDataSourceOwner<PostgreSqlInboxModule>),
            _ => dataSourceOwner,
            InstanceLifetime.Singleton));

        if (ownsDataSource && !configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(NpgsqlDataSource)))
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(NpgsqlDataSource), dataSource));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlInboxStore),
            services =>
            {
                _ = services.GetService(typeof(PostgreSqlDataSourceOwner<PostgreSqlInboxModule>));
                return new PostgreSqlInboxStore(
                    dataSource,
                    moduleBuilder.Options,
                    services.GetService(typeof(TimeProvider)) as TimeProvider);
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlInboxStoreRegistration),
            services => new PostgreSqlInboxStoreRegistration(
                    dataSource,
                    moduleBuilder.Options,
                    services.GetService(typeof(TimeProvider)) as TimeProvider),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(CreateStoreRegistration(typeof(IInboxStore)));

        configuration.DependencyRegistry.Register(CreateStoreRegistration(typeof(IInboxLeaseStore)));

        configuration.DependencyRegistry.Register(CreateStoreRegistration(typeof(IInboxStateWriter)));

        configuration.DependencyRegistry.Register(CreateStoreRegistration(typeof(IInboxDeadLetterStore)));

        configuration.DependencyRegistry.Register(CreateStoreRegistration(typeof(IInboxRetentionStore)));

        configuration.DependencyRegistry.Register(CreateStoreRegistration(typeof(IInboxDiagnosticsStore)));

        configuration.DependencyRegistry.Register(CreateStoreRegistration(typeof(IInboxMessageQuery)));

        configuration.DependencyRegistry.Register(CreateStoreRegistration(typeof(IInboxPurgeStore)));

        configuration.DependencyRegistry.Register(CreateStoreRegistration(typeof(IInboxProcessingStore)));

        configuration.DependencyRegistry.Register(CreateStoreRegistration(typeof(IInboxOperationsStore)));

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(PostgreSqlInboxSchemaInitializer),
                typeof(PostgreSqlInboxSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(PostgreSqlInboxSchemaInitializer));
        }

        var workSignal = moduleBuilder.Options.UseListenNotify
            ? (IInboxWorkSignal) new PostgreSqlInboxWorkSignal(dataSource)
            : new InboxPollingWorkSignal();

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IInboxWorkSignal), workSignal));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlInboxSchemaDiagnosticCheck),
            typeof(PostgreSqlInboxSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(typeof(PostgreSqlInboxSchemaDiagnosticCheck), "inbox.postgresql.schema");

        if (moduleBuilder.EnableAmbientTransactionProviderRegistration)
        {
            RegisterAmbientTransactionalInbox(configuration, moduleBuilder, ambientTransactionMode);
        }
    }

    /// <summary>
    ///     Registers scoped transactional inbox services resolved through the ambient PostgreSQL transaction provider.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured PostgreSQL inbox module builder.</param>
    /// <param name="ambientTransactionMode">The ambient transaction mode for scoped transactional writers.</param>
    private static void RegisterAmbientTransactionalInbox(
        IModuleConfiguration configuration,
        PostgreSqlInboxModuleBuilder moduleBuilder,
        TransactionalWriteMode ambientTransactionMode)
    {
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlTransactionalInboxParticipant),
            serviceProvider => new PostgreSqlTransactionalInboxParticipant(
                (PostgreSqlInboxStoreRegistration) (serviceProvider.GetService(typeof(PostgreSqlInboxStoreRegistration)) ?? throw new LiteBusDependencyResolutionException(typeof(PostgreSqlInboxStoreRegistration))),
                (IInboxStore) (serviceProvider.GetService(typeof(IInboxStore)) ?? throw new LiteBusDependencyResolutionException(typeof(IInboxStore))),
                serviceProvider.GetService(typeof(IPostgreSqlTransactionProvider)) as IPostgreSqlTransactionProvider,
                ambientTransactionMode),
            InstanceLifetime.Scoped));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransactionalInbox),
            serviceProvider =>
            {
                var participant = (PostgreSqlTransactionalInboxParticipant) (serviceProvider.GetService(typeof(PostgreSqlTransactionalInboxParticipant)) ?? throw new LiteBusDependencyResolutionException(typeof(PostgreSqlTransactionalInboxParticipant)));

                return new StoreBoundTransactionalInbox(
                    participant.ResolveStore(),
                    (IInboxEnvelopeFactory) (serviceProvider.GetService(typeof(IInboxEnvelopeFactory)) ?? throw new LiteBusDependencyResolutionException(typeof(IInboxEnvelopeFactory))));
            },
            InstanceLifetime.Scoped));
    }

    /// <summary>
    ///     Creates a singleton registration that resolves the shared <see cref="PostgreSqlInboxStore" /> instance.
    /// </summary>
    /// <param name="dependencyType">The service type to register.</param>
    /// <returns>A singleton factory registration.</returns>
    /// <remarks>
    ///     Every inbox role resolves the one concrete store registration, so all role interfaces return the same
    ///     instance and the concrete factory reads the <see cref="TimeProvider" /> from the resolving provider.
    /// </remarks>
    private static DependencyDescriptor CreateStoreRegistration(Type dependencyType)
    {
        return new DependencyDescriptor(
            dependencyType,
            services => services.GetService(typeof(PostgreSqlInboxStore))
                ?? throw new LiteBusDependencyResolutionException(typeof(PostgreSqlInboxStore)),
            InstanceLifetime.Singleton);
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
                _ = services.GetService(typeof(PostgreSqlDataSourceOwner<PostgreSqlInboxModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }
}
