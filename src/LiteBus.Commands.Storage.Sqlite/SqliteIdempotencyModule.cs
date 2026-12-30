using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Registers the SQLite idempotency store for command shortcuts.
/// </summary>
/// <remarks>
///     Declared as a child of <see cref="CommandModule" /> through
///     <see cref="CommandModuleBuilderSqliteExtensions.UseSqliteIdempotencyStore(CommandModuleBuilder, Action{SqliteIdempotencyModuleBuilder})" />,
///     so the store is composed inside <c>AddCommands</c> and cannot be registered without the axis whose shortcuts
///     claim through it.
/// </remarks>
public sealed class SqliteIdempotencyModule : IModule, IRequires<CommandModule>
{
    private readonly Action<SqliteIdempotencyModuleBuilder> _builder;

    /// <summary>
    ///     Creates the module with a builder action that configures the SQLite idempotency connection, options, and
    ///     transaction mode.
    /// </summary>
    /// <param name="builder">The action that configures the SQLite idempotency module builder before services are registered.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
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
