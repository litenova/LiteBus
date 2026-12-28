using System;
using System.Linq;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;
using Microsoft.Extensions.Logging;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Registers the SQLite recurring command lease and the recurring occurrence store.
/// </summary>
/// <remarks>
///     Declared as a child of <see cref="CommandModule" /> through
///     <see cref="CommandModuleBuilderSqliteExtensions.UseSqliteRecurringLease(CommandModuleBuilder, Action{SqliteRecurringLeaseModuleBuilder})" />,
///     so the lease is composed inside <c>AddCommands</c> and cannot be registered without the axis whose loops
///     acquire through it.
/// </remarks>
public sealed class SqliteRecurringLeaseModule : IModule
{
    private readonly Action<SqliteRecurringLeaseModuleBuilder>? _builder;

    private readonly bool _allowDiConnectionFactoryFallback;

    /// <summary>
    ///     Creates the module with a builder action that configures the SQLite recurring lease connection and options.
    /// </summary>
    /// <param name="builder">The action that configures the SQLite recurring lease module builder before services are registered.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public SqliteRecurringLeaseModule(Action<SqliteRecurringLeaseModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
        _allowDiConnectionFactoryFallback = false;
    }

    /// <summary>
    ///     Creates the module with no builder action, so <see cref="SqliteConnectionFactory" /> resolves from
    ///     dependency injection.
    /// </summary>
    internal SqliteRecurringLeaseModule()
    {
        _builder = null;
        _allowDiConnectionFactoryFallback = true;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new SqliteRecurringLeaseModuleBuilder();
        _builder?.Invoke(moduleBuilder);

        configuration.TryGetContext<SqliteStorageDefaults>(out var availableDefaults);

        if (moduleBuilder.ConnectionFactory is not null
            || _allowDiConnectionFactoryFallback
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
                    "A SQLite recurring lease connection must be configured. " +
                    "Call UseConnectionFactory(SqliteConnectionFactory), UseConnectionString(string), " +
                    "UseConnectionOptions(SqliteConnectionOptions), or UseExistingConnection(SqliteConnection), " +
                    "or register shared defaults with liteBus.UseSqliteDefaults(...).");
            }

            BuildCore(configuration, moduleBuilder, lateDefaults);
        });
    }

    private static void BuildCore(
        IModuleConfiguration configuration,
        SqliteRecurringLeaseModuleBuilder moduleBuilder,
        SqliteStorageDefaults? sharedDefaults)
    {
        var connectionFactory = moduleBuilder.ConnectionFactory ?? sharedDefaults?.ConnectionFactory;
        var ownsConnectionFactory = moduleBuilder.ConnectionFactory is not null && moduleBuilder.OwnsConnectionFactory;
        var enableSchemaInitialization = sharedDefaults?.ResolveSchemaInitialization(moduleBuilder.IsSchemaInitializationEnabled)
            ?? moduleBuilder.IsSchemaInitializationEnabled;

        moduleBuilder.Options.Validate();

        if (connectionFactory is not null)
        {
            var owner = new SqliteDatabaseOwner<SqliteRecurringLeaseModule>(
                connectionFactory,
                ownsConnectionFactory);

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteDatabaseOwner<SqliteRecurringLeaseModule>),
                _ => owner,
                InstanceLifetime.Singleton));

            if (!configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(SqliteConnectionFactory)))
            {
                configuration.DependencyRegistry.Register(new DependencyDescriptor(
                    typeof(SqliteConnectionFactory),
                    services =>
                    {
                        var resolvedOwner = (SqliteDatabaseOwner<SqliteRecurringLeaseModule>) (
                            services.GetService(typeof(SqliteDatabaseOwner<SqliteRecurringLeaseModule>))
                            ?? throw new LiteBusDependencyResolutionException(typeof(SqliteDatabaseOwner<SqliteRecurringLeaseModule>)));
                        return resolvedOwner.ConnectionFactory;
                    },
                    InstanceLifetime.Singleton));
            }
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteRecurringLeaseRegistration),
            services =>
            {
                var factory = ResolveConnectionFactory(services, moduleBuilder.ConnectionFactory);
                return new SqliteRecurringLeaseRegistration(factory, moduleBuilder.Options);
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IRecurringCommandLease),
            services =>
            {
                var registration = (SqliteRecurringLeaseRegistration) (
                    services.GetService(typeof(SqliteRecurringLeaseRegistration))
                    ?? throw new LiteBusDependencyResolutionException(typeof(SqliteRecurringLeaseRegistration)));
                var logger = services.GetService(typeof(ILogger<SqliteRecurringCommandLease>)) as ILogger<SqliteRecurringCommandLease>;
                var timeProvider = services.GetService(typeof(TimeProvider)) as TimeProvider;
                return new SqliteRecurringCommandLease(registration.ConnectionFactory, registration.Options, logger, timeProvider);
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IRecurringOccurrenceStore),
            services =>
            {
                var registration = (SqliteRecurringLeaseRegistration) (
                    services.GetService(typeof(SqliteRecurringLeaseRegistration))
                    ?? throw new LiteBusDependencyResolutionException(typeof(SqliteRecurringLeaseRegistration)));
                return new SqliteRecurringOccurrenceStore(registration.ConnectionFactory, registration.Options);
            },
            InstanceLifetime.Singleton));

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteRecurringLeaseSchemaInitializer),
                typeof(SqliteRecurringLeaseSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(SqliteRecurringLeaseSchemaInitializer));

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteRecurringOccurrenceSchemaInitializer),
                typeof(SqliteRecurringOccurrenceSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(SqliteRecurringOccurrenceSchemaInitializer));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteRecurringLeaseSchemaDiagnosticCheck),
            typeof(SqliteRecurringLeaseSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(SqliteRecurringLeaseSchemaDiagnosticCheck),
            SqliteRecurringLeaseSchemaDiagnosticCheck.CheckName);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteRecurringOccurrenceSchemaDiagnosticCheck),
            typeof(SqliteRecurringOccurrenceSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(SqliteRecurringOccurrenceSchemaDiagnosticCheck),
            SqliteRecurringOccurrenceSchemaDiagnosticCheck.CheckName);
    }

    private static SqliteConnectionFactory ResolveConnectionFactory(
        IServiceProvider services,
        SqliteConnectionFactory? configuredFactory)
    {
        if (configuredFactory is not null)
        {
            _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteRecurringLeaseModule>));
            return configuredFactory;
        }

        return services.GetService(typeof(SqliteConnectionFactory)) as SqliteConnectionFactory
            ?? throw new LiteBusDependencyResolutionException(typeof(SqliteConnectionFactory));
    }
}
