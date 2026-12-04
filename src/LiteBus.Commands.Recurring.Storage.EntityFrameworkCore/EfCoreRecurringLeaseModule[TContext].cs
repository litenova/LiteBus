using System;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LiteBus.Commands.Recurring.Storage.EntityFrameworkCore;

/// <summary>
///     Registers the Entity Framework Core recurring command lease and occurrence store as a child of
///     <see cref="CommandModule" />.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="IRecurringDbContext" />.</typeparam>
public sealed class EfCoreRecurringLeaseModule<TContext> : IModule, IRequires<CommandModule>
    where TContext : DbContext, IRecurringDbContext
{
    /// <summary>
    ///     The validated recurring lease options captured at registration time.
    /// </summary>
    private readonly EntityFrameworkCoreRecurringLeaseOptions _options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreRecurringLeaseModule{TContext}" /> class.
    /// </summary>
    /// <param name="options">The lease and occurrence store options.</param>
    public EfCoreRecurringLeaseModule(EntityFrameworkCoreRecurringLeaseOptions options)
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
            typeof(EntityFrameworkCoreRecurringLeaseOptions),
            options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IRecurringCommandLease),
            serviceProvider =>
            {
                var factory = ResolveFactory(serviceProvider);
                var logger = serviceProvider.GetService(typeof(ILogger<EfCoreRecurringCommandLease<TContext>>)) as ILogger<EfCoreRecurringCommandLease<TContext>>;
                var timeProvider = serviceProvider.GetService(typeof(TimeProvider)) as TimeProvider;

                return new EfCoreRecurringCommandLease<TContext>(factory, options, logger, timeProvider);
            },
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IRecurringOccurrenceStore),
            serviceProvider => new EfCoreRecurringOccurrenceStore<TContext>(
                ResolveFactory(serviceProvider),
                options),
            InstanceLifetime.Singleton));
    }

    /// <summary>
    ///     Resolves the required <see cref="IDbContextFactory{TContext}" /> from the container.
    /// </summary>
    /// <param name="serviceProvider">The root service provider.</param>
    /// <returns>The Entity Framework Core context factory.</returns>
    private static IDbContextFactory<TContext> ResolveFactory(IServiceProvider serviceProvider)
    {
        return serviceProvider.GetService(typeof(IDbContextFactory<TContext>)) as IDbContextFactory<TContext>
            ?? throw new LiteBusDependencyResolutionException(typeof(IDbContextFactory<TContext>));
    }
}
