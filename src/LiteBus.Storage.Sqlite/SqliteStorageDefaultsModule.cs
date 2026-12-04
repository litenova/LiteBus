using System;
using System.Linq;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Root module that registers the shared SQLite defaults every SQLite storage bridge without its own
///     connection builds from.
/// </summary>
/// <remarks>
///     <para>
///         Register through <c>liteBus.UseSqliteDefaults(...)</c> before the storage bridges that should share
///         it. The module publishes <see cref="SqliteStorageDefaults" /> as the module context so bridges that
///         build later read it, and registers it in dependency injection so bridges that build earlier still
///         resolve it through a composition validation once every module has built.
///     </para>
/// </remarks>
public sealed class SqliteStorageDefaultsModule : IModule
{
    /// <summary>
    ///     The defaults builder action supplied at registration time.
    /// </summary>
    private readonly Action<SqliteStorageDefaultsBuilder> _configure;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteStorageDefaultsModule" /> class.
    /// </summary>
    /// <param name="configure">The shared defaults configuration action.</param>
    /// <exception cref="ArgumentNullException"><paramref name="configure" /> is <see langword="null" />.</exception>
    public SqliteStorageDefaultsModule(Action<SqliteStorageDefaultsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        _configure = configure;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new SqliteStorageDefaultsBuilder();
        _configure(moduleBuilder);

        var defaults = moduleBuilder.Build();
        var ownsFactory = moduleBuilder.OwnsConnectionFactory;

        configuration.SetContext(defaults);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteStorageDefaults),
            defaults));

        var databaseOwner = new SqliteDatabaseOwner<SqliteStorageDefaultsModule>(
            defaults.ConnectionFactory,
            ownsFactory);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteDatabaseOwner<SqliteStorageDefaultsModule>),
            _ => databaseOwner,
            InstanceLifetime.Singleton));

        if (!configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(SqliteConnectionFactory)))
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteConnectionFactory),
                services =>
                {
                    _ = services.GetService(typeof(SqliteDatabaseOwner<SqliteStorageDefaultsModule>));
                    return defaults.ConnectionFactory;
                },
                InstanceLifetime.Singleton));
        }
    }
}
