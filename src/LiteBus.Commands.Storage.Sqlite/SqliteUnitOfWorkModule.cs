using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Registers the SQLite unit of work connection factory, database owner, and transaction provider interfaces.
/// </summary>
public sealed class SqliteUnitOfWorkModule : IModule, IRequires<CommandModule>
{
    private readonly Action<SqliteUnitOfWorkModuleBuilder>? _builder;

    /// <summary>
    ///     Creates the module with an optional builder action that configures the SQLite unit-of-work connection.
    /// </summary>
    /// <param name="builder">
    ///     The optional action that configures the unit-of-work module builder, or <see langword="null" /> to apply
    ///     builder defaults and shared SQLite defaults.
    /// </param>
    public SqliteUnitOfWorkModule(Action<SqliteUnitOfWorkModuleBuilder>? builder = null)
    {
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new SqliteUnitOfWorkModuleBuilder();
        _builder?.Invoke(moduleBuilder);

        if (moduleBuilder.ConnectionFactory is not null)
        {
            RegisterUnitOfWork(configuration, moduleBuilder.ConnectionFactory, moduleBuilder.OwnsConnectionFactory);
        }
        else if (configuration.TryGetContext<SqliteStorageDefaults>(out var sharedDefaults) && sharedDefaults is not null)
        {
            RegisterUnitOfWork(configuration, sharedDefaults.ConnectionFactory, ownsConnectionFactory: false);
        }
        else
        {
            configuration.RegisterCompositionValidation(() =>
            {
                if (configuration.TryGetContext<SqliteStorageDefaults>(out var lateDefaults) && lateDefaults is not null)
                {
                    RegisterUnitOfWork(configuration, lateDefaults.ConnectionFactory, ownsConnectionFactory: false);
                }
            });
        }

        if (!configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(IUnitOfWorkBoundary)))
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(IUnitOfWorkBoundary),
                static services => services.GetService(typeof(SqliteUnitOfWork))
                    ?? throw new LiteBusDependencyResolutionException(typeof(SqliteUnitOfWork)),
                InstanceLifetime.Scoped));
        }

        if (!configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(ISqliteTransactionProvider)))
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(ISqliteTransactionProvider),
                static services => services.GetService(typeof(SqliteUnitOfWork))
                    ?? throw new LiteBusDependencyResolutionException(typeof(SqliteUnitOfWork)),
                InstanceLifetime.Scoped));
        }
    }

    private static void RegisterUnitOfWork(
        IModuleConfiguration configuration,
        SqliteConnectionFactory connectionFactory,
        bool ownsConnectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        var owner = new SqliteDatabaseOwner<SqliteUnitOfWorkModule>(
            connectionFactory,
            ownsConnectionFactory);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SqliteDatabaseOwner<SqliteUnitOfWorkModule>),
            _ => owner,
            InstanceLifetime.Singleton));

        if (!configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(SqliteConnectionFactory)))
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteConnectionFactory),
                services =>
                {
                    var resolvedOwner = (SqliteDatabaseOwner<SqliteUnitOfWorkModule>) (
                        services.GetService(typeof(SqliteDatabaseOwner<SqliteUnitOfWorkModule>))
                        ?? throw new LiteBusDependencyResolutionException(typeof(SqliteDatabaseOwner<SqliteUnitOfWorkModule>)));
                    return resolvedOwner.ConnectionFactory;
                },
                InstanceLifetime.Singleton));
        }

        // Replace CommandModule's default type-mapped SqliteUnitOfWork registration so this unit of work always
        // uses the module's configured factory even if another SQLite module registered a separate factory first.
        configuration.DependencyRegistry.Replace(new DependencyDescriptor(
            typeof(SqliteUnitOfWork),
            services =>
            {
                var resolvedOwner = (SqliteDatabaseOwner<SqliteUnitOfWorkModule>) (
                    services.GetService(typeof(SqliteDatabaseOwner<SqliteUnitOfWorkModule>))
                    ?? throw new LiteBusDependencyResolutionException(typeof(SqliteDatabaseOwner<SqliteUnitOfWorkModule>)));
                return new SqliteUnitOfWork(resolvedOwner.ConnectionFactory);
            },
            InstanceLifetime.Scoped));
    }
}
