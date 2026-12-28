using System;
using System.Linq;
using LiteBus.Commands.Recurring;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.PostgreSql;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Registers the PostgreSQL recurring lease and occurrence store as a child of the commands module.
/// </summary>
/// <remarks>
///     Declared as a child of <see cref="CommandModule" /> through
///     <see cref="CommandModuleBuilderPostgreSqlExtensions.UsePostgreSqlRecurringLease(CommandModuleBuilder, Action{PostgreSqlRecurringLeaseModuleBuilder})" />, so the lease is composed inside
///     <c>AddCommands</c> and cannot be registered without the axis whose loops acquire through it.
/// </remarks>
public sealed class PostgreSqlRecurringLeaseModule : IModule
{
    private readonly Action<PostgreSqlRecurringLeaseModuleBuilder> _builder;

    /// <summary>
    ///     Creates a module whose configuration action runs at composition to set the data source, options, and
    ///     schema initialization.
    /// </summary>
    /// <param name="builder">Configures the data source, options, and schema initialization for this module.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public PostgreSqlRecurringLeaseModule(Action<PostgreSqlRecurringLeaseModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new PostgreSqlRecurringLeaseModuleBuilder();
        _builder(moduleBuilder);

        if (moduleBuilder.DataSource is not null)
        {
            BuildCore(
                configuration,
                moduleBuilder,
                moduleBuilder.DataSource,
                moduleBuilder.OwnsDataSource,
                moduleBuilder.IsSchemaInitializationEnabled);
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
                throw new DurableStorageConfigurationException(
                    "A PostgreSQL recurring lease data source must be configured. " +
                    "Call UseDataSource(NpgsqlDataSource) or UseConnectionString(string), " +
                    "or register shared defaults with liteBus.UsePostgreSqlDefaults(...).");
            }

            BuildWithSharedDefaults(configuration, moduleBuilder, lateDefaults);
        });
    }

    private static void BuildWithSharedDefaults(
        IModuleConfiguration configuration,
        PostgreSqlRecurringLeaseModuleBuilder moduleBuilder,
        PostgreSqlStorageDefaults sharedDefaults)
    {
        ArgumentNullException.ThrowIfNull(sharedDefaults);

        BuildCore(
            configuration,
            moduleBuilder,
            sharedDefaults.DataSource,
            ownsDataSource: false,
            sharedDefaults.ResolveSchemaInitialization(moduleBuilder.IsSchemaInitializationEnabled));
    }

    private static void BuildCore(
        IModuleConfiguration configuration,
        PostgreSqlRecurringLeaseModuleBuilder moduleBuilder,
        NpgsqlDataSource dataSource,
        bool ownsDataSource,
        bool enableSchemaInitialization)
    {
        moduleBuilder.Options.Validate();

        var dataSourceOwner = new PostgreSqlDataSourceOwner<PostgreSqlRecurringLeaseModule>(dataSource, ownsDataSource);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlDataSourceOwner<PostgreSqlRecurringLeaseModule>),
            _ => dataSourceOwner,
            InstanceLifetime.Singleton));

        if (ownsDataSource && !configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(NpgsqlDataSource)))
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(NpgsqlDataSource), dataSource));
        }

        var registration = new PostgreSqlRecurringLeaseRegistration(dataSource, moduleBuilder.Options);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlRecurringLeaseRegistration),
            registration));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IRecurringCommandLease),
            services =>
            {
                var owner = (PostgreSqlDataSourceOwner<PostgreSqlRecurringLeaseModule>) services.GetService(
                    typeof(PostgreSqlDataSourceOwner<PostgreSqlRecurringLeaseModule>))!;
                var logger = (ILogger<PostgreSqlRecurringCommandLease>?) services.GetService(
                    typeof(ILogger<PostgreSqlRecurringCommandLease>));
                return new PostgreSqlRecurringCommandLease(owner.DataSource, registration.Options, logger);
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IRecurringOccurrenceStore),
            services =>
            {
                var owner = (PostgreSqlDataSourceOwner<PostgreSqlRecurringLeaseModule>) services.GetService(
                    typeof(PostgreSqlDataSourceOwner<PostgreSqlRecurringLeaseModule>))!;
                return new PostgreSqlRecurringOccurrenceStore(owner.DataSource, registration.Options);
            },
            InstanceLifetime.Singleton));

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(PostgreSqlRecurringLeaseSchemaInitializer),
                typeof(PostgreSqlRecurringLeaseSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(PostgreSqlRecurringLeaseSchemaInitializer));

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(PostgreSqlRecurringOccurrenceSchemaInitializer),
                typeof(PostgreSqlRecurringOccurrenceSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(PostgreSqlRecurringOccurrenceSchemaInitializer));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlRecurringLeaseSchemaDiagnosticCheck),
            typeof(PostgreSqlRecurringLeaseSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(PostgreSqlRecurringLeaseSchemaDiagnosticCheck),
            PostgreSqlRecurringLeaseSchemaDiagnosticCheck.CheckName);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlRecurringOccurrenceSchemaDiagnosticCheck),
            typeof(PostgreSqlRecurringOccurrenceSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(PostgreSqlRecurringOccurrenceSchemaDiagnosticCheck),
            PostgreSqlRecurringOccurrenceSchemaDiagnosticCheck.CheckName);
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
                _ = services.GetService(typeof(PostgreSqlDataSourceOwner<PostgreSqlRecurringLeaseModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }
}
