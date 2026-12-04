using System;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Projections.Storage.EntityFrameworkCore;

/// <summary>
///     Registers the Entity Framework Core projection transaction runner for <see cref="ProjectionModuleBuilder" />.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="IProjectionDbContext" />.</typeparam>
public sealed class EfCoreProjectionModule<TContext> : IProjectionStorageModule
    where TContext : DbContext, IProjectionDbContext
{
    /// <summary>
    ///     The validated projection store options captured at registration time.
    /// </summary>
    private readonly EntityFrameworkCoreProjectionStoreOptions _options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreProjectionModule{TContext}" /> class.
    /// </summary>
    /// <param name="options">The projection store options.</param>
    public EfCoreProjectionModule(EntityFrameworkCoreProjectionStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var options = _options;

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(EntityFrameworkCoreProjectionStoreOptions),
            options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IProjectionTransactionRunner),
            serviceProvider =>
            {
                var projectionOptions = serviceProvider.GetService(typeof(ProjectionOptions)) as ProjectionOptions;

                var clock = serviceProvider.GetService(typeof(TimeProvider)) as TimeProvider;

                if (serviceProvider.GetService(typeof(IDbContextFactory<TContext>)) is IDbContextFactory<TContext> factory)
                {
                    return new EfCoreProjectionTransactionRunner<TContext>(factory, options, projectionOptions, clock);
                }

                if (serviceProvider.GetService(typeof(IServiceScopeFactory)) is IServiceScopeFactory scopeFactory)
                {
                    return new EfCoreProjectionTransactionRunner<TContext>(scopeFactory, options, projectionOptions, clock);
                }

                throw new LiteBusDependencyResolutionException(typeof(IDbContextFactory<TContext>));
            },
            InstanceLifetime.Singleton));
    }
}
