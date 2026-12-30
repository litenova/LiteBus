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
    private readonly EntityFrameworkCoreProjectionStoreOptions _options;

    /// <summary>
    ///     Creates the module with validated projection store options.
    /// </summary>
    /// <param name="options">The projection store options. Validated before use.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><c>TableName</c> in <paramref name="options" /> is blank.</exception>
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
