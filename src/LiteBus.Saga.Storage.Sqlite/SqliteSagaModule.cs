using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Module for registering the SQLite saga store.
/// </summary>
public sealed class SqliteSagaModule : ISagaStorageModule
{
    /// <summary>
    ///     The module builder action supplied at registration time.
    /// </summary>
    private readonly Action<SqliteSagaModuleBuilder> _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteSagaModule" /> class.
    /// </summary>
    /// <param name="builder">The module configuration action.</param>
    public SqliteSagaModule(Action<SqliteSagaModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new SqliteSagaModuleBuilder();
        _builder(moduleBuilder);

        if (moduleBuilder.ConnectionFactory is null)
        {
            throw new DurableStorageConfigurationException(
                "A SQLite saga connection must be configured. " +
                "Call UseConnectionFactory(SqliteConnectionFactory), UseConnectionString(string), " +
                "UseConnection(SqliteConnection), or UseConnectionOptions(SqliteConnectionOptions).");
        }

        var databaseOwner = new SqliteDatabaseOwner<SqliteSagaModule>(
            moduleBuilder.ConnectionFactory,
            moduleBuilder.OwnsConnectionFactory);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteDatabaseOwner<SqliteSagaModule>),
            _ => databaseOwner,
            InstanceLifetime.Singleton));

        if (moduleBuilder.OwnsConnectionFactory)
        {
            configuration.DependencyRegistry.Register(CreateOwnedRegistration(
                typeof(SqliteConnectionFactory),
                moduleBuilder.ConnectionFactory));
        }

        var registration = new SqliteSagaStoreRegistration(moduleBuilder.ConnectionFactory, moduleBuilder.Options);

        configuration.DependencyRegistry.Register(CreateOwnedRegistration(
            typeof(SqliteSagaStoreRegistration),
            registration));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ISagaStore),
            services => new SqliteSagaStore(
                ((SqliteDatabaseOwner<SqliteSagaModule>) services.GetService(
                    typeof(SqliteDatabaseOwner<SqliteSagaModule>))!).ConnectionFactory,
                (IMessageSerializer) services.GetService(
                    typeof(IMessageSerializer))!,
                registration.Options,
                services.GetService(typeof(TimeProvider)) as TimeProvider),
            InstanceLifetime.Singleton));

        if (moduleBuilder.IsSchemaInitializationEnabled)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteSagaSchemaInitializer),
                typeof(SqliteSagaSchemaInitializer)));

            configuration.RegisterStartupTask(typeof(SqliteSagaSchemaInitializer));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteSagaSchemaDiagnosticCheck),
            typeof(SqliteSagaSchemaDiagnosticCheck),
            InstanceLifetime.Singleton));

        configuration.RegisterDiagnosticCheck(
            typeof(SqliteSagaSchemaDiagnosticCheck),
            SqliteSagaSchemaDiagnosticCheck.CheckName);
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
                _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteSagaModule>));
                return instance;
            },
            InstanceLifetime.Singleton);
    }
}
