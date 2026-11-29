using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Module for registering the SQLite <see cref="SqliteUnitOfWork" /> connection factory, owner, and transaction
///     provider interfaces.
/// </summary>
public sealed class SqliteUnitOfWorkModule : IModule, IRequires<CommandModule>
{
    /// <summary>
    ///     The optional module builder action supplied at registration time.
    /// </summary>
    private readonly Action<SqliteUnitOfWorkModuleBuilder>? _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteUnitOfWorkModule" /> class.
    /// </summary>
    /// <param name="builder">The optional module configuration action.</param>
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
            var owner = new SqliteDatabaseOwner<SqliteUnitOfWorkModule>(
                moduleBuilder.ConnectionFactory,
                moduleBuilder.OwnsConnectionFactory);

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
}
