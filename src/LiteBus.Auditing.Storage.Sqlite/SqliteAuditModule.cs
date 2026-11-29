using System;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Module for registering the SQLite audit store.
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
    /// <summary>
    ///     The module builder action supplied at registration time.
    /// </summary>
    private readonly Action<SqliteAuditModuleBuilder> _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteAuditModule" /> class.
    /// </summary>
    /// <param name="builder">The module configuration action.</param>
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

        if (moduleBuilder.ConnectionFactory is null)
        {
            throw new DurableStorageConfigurationException(
                "A SQLite audit connection must be configured. " +
                "Call UseConnectionFactory(SqliteConnectionFactory), UseConnectionString(string), " +
                "UseConnection(SqliteConnection), or UseConnectionOptions(SqliteConnectionOptions).");
        }

        moduleBuilder.Options.Validate();

        var databaseOwner = new SqliteDatabaseOwner<SqliteAuditModule>(
            moduleBuilder.ConnectionFactory,
            moduleBuilder.OwnsConnectionFactory);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteDatabaseOwner<SqliteAuditModule>),
            _ => databaseOwner,
            InstanceLifetime.Singleton));

        if (moduleBuilder.OwnsConnectionFactory)
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(
                typeof(SqliteConnectionFactory),
                moduleBuilder.ConnectionFactory));
        }

        var registration = new SqliteAuditStoreRegistration(moduleBuilder.ConnectionFactory, moduleBuilder.Options);

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(
            typeof(SqliteAuditStoreRegistration),
            registration));

        if (moduleBuilder.IsSchemaInitializationEnabled)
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
