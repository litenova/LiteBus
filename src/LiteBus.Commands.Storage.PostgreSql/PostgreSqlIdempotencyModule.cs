using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.Commands.Storage.PostgreSql;

/// <summary>
///     Registers the PostgreSQL idempotency store as a child of the commands module.
/// </summary>
/// <remarks>
///     Declared as a child of <see cref="CommandModule" /> through
///     <see cref="CommandModuleBuilderPostgreSqlExtensions.UsePostgreSqlIdempotencyStore(CommandModuleBuilder, Action{PostgreSqlIdempotencyModuleBuilder})" />, so the store is composed inside
///     <c>AddCommands</c> and cannot be registered without the axis whose shortcuts claim through it.
/// </remarks>
public sealed class PostgreSqlIdempotencyModule : IModule, IRequires<CommandModule>
{
    private readonly Action<PostgreSqlIdempotencyModuleBuilder> _builder;

    /// <summary>
    ///     Creates the module. The configuration action runs during composition and sets the data source and options.
    /// </summary>
    /// <param name="builder">Configures the data source, options, and schema initialization for this module.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public PostgreSqlIdempotencyModule(Action<PostgreSqlIdempotencyModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new PostgreSqlIdempotencyModuleBuilder();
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
                    "A PostgreSQL idempotency data source must be configured. " +
                    "Call UseDataSource(NpgsqlDataSource) or UseConnectionString(string), " +
                    "or register shared defaults with liteBus.UsePostgreSqlDefaults(...).");
            }

            BuildWithSharedDefaults(configuration, moduleBuilder, lateDefaults);
        });
    }

    private static void BuildWithSharedDefaults(
        IModuleConfiguration configuration,
        PostgreSqlIdempotencyModuleBuilder moduleBuilder,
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
        PostgreSqlIdempotencyModuleBuilder moduleBuilder,
        NpgsqlDataSource dataSource,
        bool ownsDataSource,
        bool enableSchemaInitialization)
    {
        moduleBuilder.Options.Validate();

        var dataSourceOwner = new PostgreSqlDataSourceOwner<PostgreSqlIdempotencyModule>(dataSource, ownsDataSource);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlDataSourceOwner<PostgreSqlIdempotencyModule>),
            _ => dataSourceOwner,
            InstanceLifetime.Singleton));

        if (ownsDataSource && !configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(NpgsqlDataSource)))
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(NpgsqlDataSource), dataSource));
        }

        var store = new PostgreSqlIdempotencyStore(dataSource, moduleBuilder.Options);
        var registration = new PostgreSqlIdempotencyStoreRegistration(dataSource, moduleBuilder.Options);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlIdempotencyStoreRegistration),
            registration));

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(IIdempotencyStore), store));

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(PostgreSqlIdempotencySchemaInitializer),
                typeof(PostgreSqlIdempotencySchemaInitializer)));

            configuration.RegisterStartupTask(typeof(PostgreSqlIdempotencySchemaInitializer));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlIdempotencySchemaDiagnosticCheck),
            typeof(PostgreSqlIdempotencySchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(PostgreSqlIdempotencySchemaDiagnosticCheck),
            PostgreSqlIdempotencySchemaDiagnosticCheck.CheckName);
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
                _ = services.GetService(typeof(PostgreSqlDataSourceOwner<PostgreSqlIdempotencyModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }
}
