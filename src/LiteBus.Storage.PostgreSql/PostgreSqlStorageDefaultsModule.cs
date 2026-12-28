using System;
using System.Linq;
using LiteBus.Runtime.Abstractions;
using Npgsql;

namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     Root module that registers the shared PostgreSQL defaults every PostgreSQL storage bridge without its own
///     data source builds from.
/// </summary>
/// <remarks>
///     <para>
///         Register through <c>liteBus.UsePostgreSqlDefaults(...)</c> before the storage bridges that should share
///         it. The module publishes <see cref="PostgreSqlStorageDefaults" /> as the module context so bridges that
///         build later read it, and registers it in dependency injection so bridges that build earlier still
///         resolve it through a composition validation once every module has built.
///     </para>
/// </remarks>
public sealed class PostgreSqlStorageDefaultsModule : IModule
{
    private readonly Action<PostgreSqlStorageDefaultsBuilder> _configure;

    /// <summary>
    ///     Creates a <see cref="PostgreSqlStorageDefaultsModule" /> that applies <paramref name="configure" /> when
    ///     the module builds.
    /// </summary>
    /// <param name="configure">The action that configures the shared PostgreSQL defaults.</param>
    /// <exception cref="ArgumentNullException"><paramref name="configure" /> is <see langword="null" />.</exception>
    public PostgreSqlStorageDefaultsModule(Action<PostgreSqlStorageDefaultsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        _configure = configure;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new PostgreSqlStorageDefaultsBuilder();
        _configure(moduleBuilder);

        var defaults = moduleBuilder.Build();
        var ownsDataSource = moduleBuilder.OwnsDataSource;

        configuration.SetContext(defaults);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlStorageDefaults),
            defaults));

        var dataSourceOwner = new PostgreSqlDataSourceOwner<PostgreSqlStorageDefaultsModule>(
            defaults.DataSource,
            ownsDataSource);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(PostgreSqlDataSourceOwner<PostgreSqlStorageDefaultsModule>),
            _ => dataSourceOwner,
            InstanceLifetime.Singleton));

        if (!configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(NpgsqlDataSource)))
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(NpgsqlDataSource),
                services =>
                {
                    _ = services.GetService(typeof(PostgreSqlDataSourceOwner<PostgreSqlStorageDefaultsModule>));
                    return defaults.DataSource;
                },
                InstanceLifetime.Singleton));
        }
    }
}
