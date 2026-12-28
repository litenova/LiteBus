using System;
using System.Linq;
using LiteBus.Auditing.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.Auditing.Storage.PostgreSql;

/// <summary>
///     Registers the PostgreSQL audit store with the auditing module.
/// </summary>
/// <remarks>
///     <para>
///         The configuration action runs when the module builds, so the data source and the table options are read
///         then, not at registration time. <c>AuditingModuleBuilder.UsePostgreSqlStore</c> registers this module as a
///         child of the auditing module. This module registers the Npgsql data source, the table options, the schema
///         bootstrap, and the schema probe.
///     </para>
///     <para>
///         The chain store, the trail, the default canonicalizer, mapper, and segmenter are registered by
///         <see cref="AuditingModule" />, which closes the open-generic types recorded over the configured document
///         type. This module registers none of them, so no second binding for the same service fails composition. An
///         application with its own document type registers its own canonicalizer for that closed type.
///     </para>
/// </remarks>
public sealed class PostgreSqlAuditModule : IModule
{
    private readonly Action<PostgreSqlAuditModuleBuilder> _builder;

    /// <summary>
    ///     Creates the PostgreSQL audit module from a configuration action.
    /// </summary>
    /// <param name="builder">Configuration action run at Build time to supply the data source and table options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public PostgreSqlAuditModule(Action<PostgreSqlAuditModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new PostgreSqlAuditModuleBuilder();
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
                    "A PostgreSQL audit data source must be configured. " +
                    "Call UseDataSource(NpgsqlDataSource) or UseConnectionString(string), " +
                    "or register shared defaults with liteBus.UsePostgreSqlDefaults(...).");
            }

            BuildWithSharedDefaults(configuration, moduleBuilder, lateDefaults);
        });
    }

    private static void BuildWithSharedDefaults(
        IModuleConfiguration configuration,
        PostgreSqlAuditModuleBuilder moduleBuilder,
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
        PostgreSqlAuditModuleBuilder moduleBuilder,
        NpgsqlDataSource dataSource,
        bool ownsDataSource,
        bool enableSchemaInitialization)
    {
        moduleBuilder.Options.Validate();

        var dataSourceOwner = new PostgreSqlDataSourceOwner<PostgreSqlAuditModule>(
            dataSource,
            ownsDataSource);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlDataSourceOwner<PostgreSqlAuditModule>),
            _ => dataSourceOwner,
            InstanceLifetime.Singleton));

        if (ownsDataSource && !configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(NpgsqlDataSource)))
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(typeof(NpgsqlDataSource), dataSource));
        }

        var registration = new PostgreSqlAuditStoreRegistration(dataSource, moduleBuilder.Options);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlAuditStoreRegistration),
            services =>
            {
                _ = services.GetService(typeof(PostgreSqlDataSourceOwner<PostgreSqlAuditModule>));
                return registration;
            },
            InstanceLifetime.Singleton));

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(PostgreSqlAuditSchemaInitializer),
                typeof(PostgreSqlAuditSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(PostgreSqlAuditSchemaInitializer));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlAuditSchemaDiagnosticCheck),
            typeof(PostgreSqlAuditSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(PostgreSqlAuditSchemaDiagnosticCheck),
            PostgreSqlAuditSchemaDiagnosticCheck.CheckName);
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
                _ = services.GetService(typeof(PostgreSqlDataSourceOwner<PostgreSqlAuditModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }
}
