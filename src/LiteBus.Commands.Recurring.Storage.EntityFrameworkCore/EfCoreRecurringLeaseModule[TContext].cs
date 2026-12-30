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
    private readonly EntityFrameworkCoreRecurringLeaseOptions _options;

    /// <summary>
    ///     Creates the module with validated lease and occurrence store options.
    /// </summary>
    /// <param name="options">Lease table, occurrence table, and timing options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">A configured table name is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A configured lease or renewal duration is zero or negative, or the renewal interval is set at or above the lease duration.</exception>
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

    private static IDbContextFactory<TContext> ResolveFactory(IServiceProvider serviceProvider)
    {
        return serviceProvider.GetService(typeof(IDbContextFactory<TContext>)) as IDbContextFactory<TContext>
            ?? throw new LiteBusDependencyResolutionException(typeof(IDbContextFactory<TContext>));
    }
}
