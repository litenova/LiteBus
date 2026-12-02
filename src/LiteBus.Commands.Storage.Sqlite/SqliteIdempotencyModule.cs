using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Module for registering the SQLite idempotency store.
/// </summary>
/// <remarks>
///     Declared as a child of <see cref="CommandModule" /> through
///     <see cref="CommandModuleBuilderSqliteExtensions.UseSqliteIdempotencyStore(CommandModuleBuilder, Action{SqliteIdempotencyModuleBuilder})" />,
///     so the store is composed inside <c>AddCommands</c> and cannot be registered without the axis whose shortcuts
///     claim through it.
/// </remarks>
public sealed class SqliteIdempotencyModule : IModule, IRequires<CommandModule>
{
    /// <summary>
    ///     The module builder action supplied at registration time.
    /// </summary>
    private readonly Action<SqliteIdempotencyModuleBuilder> _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteIdempotencyModule" /> class.
    /// </summary>
    /// <param name="builder">The module configuration action.</param>
    public SqliteIdempotencyModule(Action<SqliteIdempotencyModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new SqliteIdempotencyModuleBuilder();
        _builder(moduleBuilder);

        configuration.TryGetContext<SqliteStorageDefaults>(out var availableDefaults);

        if (moduleBuilder.ConnectionFactory is not null
            || moduleBuilder.EnableAmbientTransactionProviderRegistration
            || availableDefaults is not null)
        {
            BuildCore(configuration, moduleBuilder, availableDefaults);
            return;
        }

        configuration.RegisterCompositionValidation(() =>
        {
            if (!configuration.TryGetContext<SqliteStorageDefaults>(out var lateDefaults) || lateDefaults is null)
            {
                throw new DurableStorageConfigurationException(
                    "A SQLite idempotency connection must be configured. " +
                    "Call UseConnectionFactory(SqliteConnectionFactory), UseConnectionString(string), " +
                    "UseConnectionOptions(SqliteConnectionOptions), or UseExistingConnection(SqliteConnection), " +
                    "or register shared defaults with liteBus.UseSqliteDefaults(...).");
            }

            BuildCore(configuration, moduleBuilder, lateDefaults);
        });
    }

    /// <summary>
    ///     Registers the SQLite idempotency store and its hosting entries from the builder and the shared defaults.
    /// </summary>
    /// <param name="configuration">The module configuration receiving service registrations.</param>
    /// <param name="moduleBuilder">The configured SQLite idempotency module builder.</param>
    /// <param name="sharedDefaults">
    ///     The shared SQLite defaults when the bridge uses them; otherwise <see langword="null" />.
    /// </param>
    private static void BuildCore(
        IModuleConfiguration configuration,
        SqliteIdempotencyModuleBuilder moduleBuilder,
        SqliteStorageDefaults? sharedDefaults)
    {
        var connectionFactory = moduleBuilder.ConnectionFactory ?? sharedDefaults?.ConnectionFactory;
        var ownsConnectionFactory = moduleBuilder.ConnectionFactory is not null && moduleBuilder.OwnsConnectionFactory;
        var enableSchemaInitialization = sharedDefaults?.ResolveSchemaInitialization(moduleBuilder.IsSchemaInitializationEnabled)
            ?? moduleBuilder.IsSchemaInitializationEnabled;
        var ambientTransactionMode = moduleBuilder.AmbientTransactionModeConfigured
            ? moduleBuilder.TransactionalWriteMode
            : sharedDefaults?.AmbientTransactionMode ?? moduleBuilder.TransactionalWriteMode;

        moduleBuilder.Options.Validate();

        if (connectionFactory is not null)
        {
            var owner = new SqliteDatabaseOwner<SqliteIdempotencyModule>(
                connectionFactory,
                ownsConnectionFactory);

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteDatabaseOwner<SqliteIdempotencyModule>),
                _ => owner,
                InstanceLifetime.Singleton));

            if (!configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(SqliteConnectionFactory)))
            {
                configuration.DependencyRegistry.Register(new DependencyDescriptor(
                    typeof(SqliteConnectionFactory),
                    services =>
                    {
                        var resolvedOwner = (SqliteDatabaseOwner<SqliteIdempotencyModule>) (
                            services.GetService(typeof(SqliteDatabaseOwner<SqliteIdempotencyModule>))
                            ?? throw new LiteBusDependencyResolutionException(typeof(SqliteDatabaseOwner<SqliteIdempotencyModule>)));
                        return resolvedOwner.ConnectionFactory;
                    },
                    InstanceLifetime.Singleton));
            }
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteIdempotencyStoreRegistration),
            services =>
            {
                var factory = ResolveConnectionFactory(services, moduleBuilder.ConnectionFactory, required: true)!;
                return new SqliteIdempotencyStoreRegistration(factory, moduleBuilder.Options);
            },
            InstanceLifetime.Singleton));

        if (moduleBuilder.EnableAmbientTransactionProviderRegistration)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(IIdempotencyStore),
                services =>
                {
                    var requireFactory = ambientTransactionMode == SqliteTransactionalWriteMode.AllowImmediateCommit;
                    var factory = ResolveConnectionFactory(services, moduleBuilder.ConnectionFactory, required: requireFactory);
                    var transactionProvider = services.GetService(typeof(ISqliteTransactionProvider)) as ISqliteTransactionProvider;
                    var timeProvider = services.GetService(typeof(TimeProvider)) as TimeProvider;

                    return new SqliteTransactionalIdempotencyStore(
                        factory,
                        transactionProvider,
                        moduleBuilder.Options,
                        ambientTransactionMode,
                        timeProvider);
                },
                InstanceLifetime.Scoped));
        }
        else
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(IIdempotencyStore),
                services =>
                {
                    var factory = ResolveConnectionFactory(services, moduleBuilder.ConnectionFactory, required: true)!;
                    var timeProvider = services.GetService(typeof(TimeProvider)) as TimeProvider;
                    return new SqliteIdempotencyStore(factory, moduleBuilder.Options, timeProvider);
                },
                InstanceLifetime.Singleton));
        }

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteIdempotencySchemaInitializer),
                typeof(SqliteIdempotencySchemaInitializer)));

            configuration.RegisterStartupTask(typeof(SqliteIdempotencySchemaInitializer));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteIdempotencySchemaDiagnosticCheck),
            typeof(SqliteIdempotencySchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(SqliteIdempotencySchemaDiagnosticCheck),
            SqliteIdempotencySchemaDiagnosticCheck.CheckName);
    }

    /// <summary>
    ///     Resolves the <see cref="SqliteConnectionFactory" /> for the module, capturing the module owner when present.
    /// </summary>
    /// <param name="services">The dependency injection service provider.</param>
    /// <param name="configuredFactory">The factory configured directly on the module builder, if any.</param>
    /// <param name="required">Whether missing resolution should throw <see cref="LiteBusDependencyResolutionException" />.</param>
    /// <returns>The resolved connection factory, or <see langword="null" /> when optional and unregistered.</returns>
    private static SqliteConnectionFactory? ResolveConnectionFactory(
        IServiceProvider services,
        SqliteConnectionFactory? configuredFactory,
        bool required)
    {
        if (configuredFactory is not null)
        {
            _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteIdempotencyModule>));
            return configuredFactory;
        }

        var fromContainer = services.GetService(typeof(SqliteConnectionFactory)) as SqliteConnectionFactory;

        if (fromContainer is null && required)
        {
            throw new LiteBusDependencyResolutionException(typeof(SqliteConnectionFactory));
        }

        return fromContainer;
    }
}
