using System;
using System.Linq;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Registers the SQLite audit store with the auditing module.
/// </summary>
/// <remarks>
///     <para>
///         Declared with a configuration action: the action runs when the module builds, so the connection factory and
///         the table options are read then and not at registration time.
///         <see cref="AuditingModuleBuilderSqliteExtensions.UseSqliteStore" /> registers this module as a child of the
///         auditing module. This module registers the database owner, the connection factory when module-owned, the
///         store registration, the schema initializer, and the schema probe. The chain store and the trail themselves
///         are registered by <see cref="AuditingModule" />, which closes the open-generic types that
///         <see cref="AuditingModuleBuilderSqliteExtensions.UseSqliteStore" /> recorded over the configured document
///         type.
///     </para>
/// </remarks>
public sealed class SqliteAuditModule : IModule
{
    private readonly Action<SqliteAuditModuleBuilder> _builder;

    /// <summary>
    ///     Creates the SQLite audit module from a configuration action.
    /// </summary>
    /// <param name="builder">Configuration action run at Build time to supply the connection factory and table options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public SqliteAuditModule(Action<SqliteAuditModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new SqliteAuditModuleBuilder();
        _builder(moduleBuilder);

        if (moduleBuilder.ConnectionFactory is not null)
        {
            BuildCore(
                configuration,
                moduleBuilder,
                moduleBuilder.ConnectionFactory,
                moduleBuilder.OwnsConnectionFactory,
                moduleBuilder.IsSchemaInitializationEnabled);
            return;
        }

        if (configuration.TryGetContext<SqliteStorageDefaults>(out var sharedDefaults) && sharedDefaults is not null)
        {
            BuildWithSharedDefaults(configuration, moduleBuilder, sharedDefaults);
            return;
        }

        configuration.RegisterCompositionValidation(() =>
        {
            if (!configuration.TryGetContext<SqliteStorageDefaults>(out var lateDefaults) || lateDefaults is null)
            {
                throw new DurableStorageConfigurationException(
                    "A SQLite audit connection must be configured. " +
                    "Call UseConnectionFactory(SqliteConnectionFactory), UseConnectionString(string), " +
                    "UseConnection(SqliteConnection), or UseConnectionOptions(SqliteConnectionOptions), " +
                    "or register shared defaults with liteBus.UseSqliteDefaults(...).");
            }

            BuildWithSharedDefaults(configuration, moduleBuilder, lateDefaults);
        });
    }

    private static void BuildWithSharedDefaults(
        IModuleConfiguration configuration,
        SqliteAuditModuleBuilder moduleBuilder,
        SqliteStorageDefaults sharedDefaults)
    {
        ArgumentNullException.ThrowIfNull(sharedDefaults);

        BuildCore(
            configuration,
            moduleBuilder,
            sharedDefaults.ConnectionFactory,
            ownsConnectionFactory: false,
            sharedDefaults.ResolveSchemaInitialization(moduleBuilder.IsSchemaInitializationEnabled));
    }

    private static void BuildCore(
        IModuleConfiguration configuration,
        SqliteAuditModuleBuilder moduleBuilder,
        SqliteConnectionFactory connectionFactory,
        bool ownsConnectionFactory,
        bool enableSchemaInitialization)
    {
        moduleBuilder.Options.Validate();

        var databaseOwner = new SqliteDatabaseOwner<SqliteAuditModule>(
            connectionFactory,
            ownsConnectionFactory);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteDatabaseOwner<SqliteAuditModule>),
            _ => databaseOwner,
            InstanceLifetime.Singleton));

        if (ownsConnectionFactory && !configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(SqliteConnectionFactory)))
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(
                typeof(SqliteConnectionFactory),
                connectionFactory));
        }

        var registration = new SqliteAuditStoreRegistration(connectionFactory, moduleBuilder.Options);

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(
            typeof(SqliteAuditStoreRegistration),
            registration));

        if (enableSchemaInitialization)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteAuditSchemaInitializer),
                typeof(SqliteAuditSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(SqliteAuditSchemaInitializer));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteAuditSchemaDiagnosticCheck),
            typeof(SqliteAuditSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(SqliteAuditSchemaDiagnosticCheck),
            SqliteAuditSchemaDiagnosticCheck.CheckName);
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
    ///     created. A prebuilt instance registration would not: Microsoft dependency injection never disposes one.
    /// </remarks>
    private static DependencyDescriptor CreateOwnedRegistration(Type dependencyType, object instance)
    {
        return new DependencyDescriptor(
            dependencyType,
            services =>
            {
                _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteAuditModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }
}
