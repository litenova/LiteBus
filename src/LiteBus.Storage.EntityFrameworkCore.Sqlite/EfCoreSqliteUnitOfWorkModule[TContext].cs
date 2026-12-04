using System;
using System.Linq;
using LiteBus.Commands;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Storage.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.EntityFrameworkCore.Sqlite;

/// <summary>
///     Module for registering the Entity Framework Core SQLite <see cref="EfCoreSqliteUnitOfWork{TContext}" />
///     connection factory, owner, and transaction provider interfaces.
/// </summary>
/// <typeparam name="TContext">The application database context type.</typeparam>
public sealed class EfCoreSqliteUnitOfWorkModule<TContext> : IModule, IRequires<CommandModule>
    where TContext : DbContext
{
    /// <summary>
    ///     The optional module builder action supplied at registration time.
    /// </summary>
    private readonly Action<EfCoreSqliteUnitOfWorkModuleBuilder>? _builder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreSqliteUnitOfWorkModule{TContext}" /> class.
    /// </summary>
    /// <param name="builder">The optional module configuration action.</param>
    public EfCoreSqliteUnitOfWorkModule(Action<EfCoreSqliteUnitOfWorkModuleBuilder>? builder = null)
    {
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new EfCoreSqliteUnitOfWorkModuleBuilder();
        _builder?.Invoke(moduleBuilder);

        if (moduleBuilder.ConnectionFactory is not null)
        {
            var owner = new SqliteDatabaseOwner<EfCoreSqliteUnitOfWorkModule<TContext>>(
                moduleBuilder.ConnectionFactory,
                moduleBuilder.OwnsConnectionFactory);

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(SqliteDatabaseOwner<EfCoreSqliteUnitOfWorkModule<TContext>>),
                _ => owner,
                InstanceLifetime.Singleton));

            if (!configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(SqliteConnectionFactory)))
            {
                configuration.DependencyRegistry.Register(new DependencyDescriptor(
                    typeof(SqliteConnectionFactory),
                    services =>
                    {
                        var resolvedOwner = (SqliteDatabaseOwner<EfCoreSqliteUnitOfWorkModule<TContext>>) (
                            services.GetService(typeof(SqliteDatabaseOwner<EfCoreSqliteUnitOfWorkModule<TContext>>))
                            ?? throw new LiteBusDependencyResolutionException(typeof(SqliteDatabaseOwner<EfCoreSqliteUnitOfWorkModule<TContext>>)));
                        return resolvedOwner.ConnectionFactory;
                    },
                    InstanceLifetime.Singleton));
            }

            // Replace the command module type-mapped registration so this unit of work always uses the
            // module-configured factory even when another SQLite module registered a separate factory first.
            configuration.DependencyRegistry.Replace(new DependencyDescriptor(
                typeof(EfCoreSqliteUnitOfWork<TContext>),
                services =>
                {
                    var dbContext = (TContext) (
                        services.GetService(typeof(TContext))
                        ?? throw new LiteBusDependencyResolutionException(typeof(TContext)));
                    var resolvedOwner = (SqliteDatabaseOwner<EfCoreSqliteUnitOfWorkModule<TContext>>) (
                        services.GetService(typeof(SqliteDatabaseOwner<EfCoreSqliteUnitOfWorkModule<TContext>>))
                        ?? throw new LiteBusDependencyResolutionException(typeof(SqliteDatabaseOwner<EfCoreSqliteUnitOfWorkModule<TContext>>)));
                    return new EfCoreSqliteUnitOfWork<TContext>(dbContext, resolvedOwner.ConnectionFactory, services);
                },
                InstanceLifetime.Scoped));
        }

        if (!configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(IUnitOfWorkBoundary)))
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(IUnitOfWorkBoundary),
                static services => services.GetService(typeof(EfCoreSqliteUnitOfWork<TContext>))
                    ?? throw new LiteBusDependencyResolutionException(typeof(EfCoreSqliteUnitOfWork<TContext>)),
                InstanceLifetime.Scoped));
        }

        if (!configuration.DependencyRegistry.Any(static descriptor => descriptor.DependencyType == typeof(ISqliteTransactionProvider)))
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(ISqliteTransactionProvider),
                static services => services.GetService(typeof(EfCoreSqliteUnitOfWork<TContext>))
                    ?? throw new LiteBusDependencyResolutionException(typeof(EfCoreSqliteUnitOfWork<TContext>)),
                InstanceLifetime.Scoped));
        }
    }
}
