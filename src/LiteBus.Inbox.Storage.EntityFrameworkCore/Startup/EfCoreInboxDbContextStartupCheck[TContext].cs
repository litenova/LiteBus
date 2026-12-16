using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Inbox.Storage.EntityFrameworkCore.Startup;

/// <summary>
///     Verifies the configured inbox database context resolves from a new scope during host startup.
/// </summary>
/// <typeparam name="TContext">The application database context type configured through <c>UseDbContext&lt;TContext&gt;()</c>.</typeparam>
/// <remarks>
///     The inbox store creates contexts through <see cref="IDbContextFactory{TContext}" />, while transactional
///     acceptance resolves the scoped <typeparamref name="TContext" /> itself. The check fails startup when either
///     contract is missing and names the registration call that provides it. When the save-changes interceptor is
///     registered in dependency injection, the check also verifies that the registered singleton instance itself is
///     attached to the resolved context options, so staged envelopes cannot be lost silently because a separately
///     constructed interceptor was attached instead of the singleton that transactional acceptance enqueues into.
/// </remarks>
public sealed class EfCoreInboxDbContextStartupCheck<TContext> : IStartupTask
    where TContext : DbContext
{
    /// <summary>
    ///     Gets the root provider used to open the scope the check resolves from.
    /// </summary>
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreInboxDbContextStartupCheck{TContext}" /> class.
    /// </summary>
    /// <param name="serviceProvider">The root provider used to open the scope the check resolves from.</param>
    public EfCoreInboxDbContextStartupCheck(IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);

        _serviceProvider = serviceProvider;
    }

    /// <inheritdoc />
    public Task RunAsync(CancellationToken cancellationToken)
    {
        // The application container's own scope comes first: the context is registered there, and a LiteBus dispatch
        // scope over a root provider would resolve the scoped context from the root.
        if (_serviceProvider.GetService(typeof(IServiceScopeFactory)) is IServiceScopeFactory serviceScopeFactory)
        {
            using var serviceScope = serviceScopeFactory.CreateScope();

            ThrowWhenUnresolvable(serviceScope.ServiceProvider);
        }
        else if (_serviceProvider.GetService(typeof(IMessageDispatchScopeFactory)) is IMessageDispatchScopeFactory scopeFactory)
        {
            using var scope = scopeFactory.CreateScope();

            ThrowWhenUnresolvable(scope.ServiceProvider);
        }
        else
        {
            ThrowWhenUnresolvable(_serviceProvider);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    ///     Throws when the factory, the scoped context, or the attached save-changes interceptor is missing.
    /// </summary>
    /// <param name="serviceProvider">The provider used for resolution.</param>
    private static void ThrowWhenUnresolvable(IServiceProvider serviceProvider)
    {
        var contextName = typeof(TContext).Name;

        if (serviceProvider.GetService(typeof(IDbContextFactory<TContext>)) is null)
        {
            throw new DurableStorageConfigurationException(
                $"The Entity Framework Core inbox store is configured with database context '{contextName}', " +
                "but resolving IDbContextFactory<" + contextName + "> from a new scope failed. Register it with the application container, for example " +
                $"services.AddDbContextFactory<{contextName}>(options => ...), which registers the factory the inbox " +
                "store uses to create one context per operation.");
        }

        if (serviceProvider.GetService(typeof(TContext)) is not TContext dbContext)
        {
            throw new DurableStorageConfigurationException(
                $"The Entity Framework Core inbox store is configured with database context '{contextName}', " +
                "but resolving it from a new scope failed. Register it with the application container, for example " +
                $"services.AddDbContextFactory<{contextName}>(options => ...), which registers the factory and the scoped " +
                "context, so the inbox " +
                "store and transactional writers can resolve it.");
        }

        try
        {
            ThrowWhenSaveChangesInterceptorNotAttached(serviceProvider, dbContext);
        }
        finally
        {
            if (dbContext is IDisposable disposableDbContext)
            {
                disposableDbContext.Dispose();
            }
        }
    }

    /// <summary>
    ///     Throws when transactional setup is registered but the dependency injection singleton save-changes
    ///     interceptor is not the instance attached to the resolved context options.
    /// </summary>
    /// <param name="serviceProvider">The provider used for resolution.</param>
    /// <param name="dbContext">The resolved database context whose options are inspected.</param>
    private static void ThrowWhenSaveChangesInterceptorNotAttached(
        IServiceProvider serviceProvider,
        TContext dbContext)
    {
        if (serviceProvider.GetService(typeof(LiteBusInboxSaveChangesInterceptor)) is not LiteBusInboxSaveChangesInterceptor singleton)
        {
            return;
        }

        if (HasAttachedSingletonInterceptor(dbContext, singleton) || HasAttachedSingletonInterceptor(serviceProvider, singleton))
        {
            return;
        }

        var contextName = typeof(TContext).Name;

        throw new DurableStorageConfigurationException(
            $"The Entity Framework Core inbox store is configured with database context '{contextName}' and transactional " +
            "acceptance is enabled, but the LiteBusInboxSaveChangesInterceptor singleton registered in dependency injection " +
            "is not attached to the context options, or a separate LiteBusInboxSaveChangesInterceptor instance is attached instead. " +
            "Add optionsBuilder.AddLiteBusInboxInterceptor(interceptor) to your DbContext configuration, resolving the " +
            "interceptor from dependency injection so the registered singleton instance itself is attached, and staged inbox envelopes flush during SaveChanges.");
    }

    /// <summary>
    ///     Determines whether the options of the resolved context carry the singleton inbox save-changes interceptor.
    /// </summary>
    /// <param name="dbContext">The resolved database context.</param>
    /// <param name="singleton">The dependency injection singleton instance to compare by reference.</param>
    /// <returns><see langword="true" /> when the singleton instance is attached to the context options.</returns>
    private static bool HasAttachedSingletonInterceptor(DbContext dbContext, LiteBusInboxSaveChangesInterceptor singleton)
    {
        var options = ((IInfrastructure<IServiceProvider>) dbContext).Instance.GetService(typeof(DbContextOptions)) as DbContextOptions;

        return HasAttachedSingletonInterceptor(options, singleton);
    }

    /// <summary>
    ///     Determines whether the options resolved from the provider carry the singleton inbox save-changes interceptor.
    /// </summary>
    /// <param name="serviceProvider">The provider used for resolution.</param>
    /// <param name="singleton">The dependency injection singleton instance to compare by reference.</param>
    /// <returns><see langword="true" /> when the singleton instance is attached to the resolved options.</returns>
    private static bool HasAttachedSingletonInterceptor(IServiceProvider serviceProvider, LiteBusInboxSaveChangesInterceptor singleton)
    {
        var options = serviceProvider.GetService(typeof(DbContextOptions<TContext>)) as DbContextOptions;

        return HasAttachedSingletonInterceptor(options, singleton);
    }

    /// <summary>
    ///     Determines whether the given context options carry the singleton inbox save-changes interceptor instance.
    /// </summary>
    /// <param name="options">The context options to inspect, or <see langword="null" /> when none resolved.</param>
    /// <param name="singleton">The dependency injection singleton instance to compare by reference.</param>
    /// <returns><see langword="true" /> when the singleton instance is attached.</returns>
    private static bool HasAttachedSingletonInterceptor(DbContextOptions? options, LiteBusInboxSaveChangesInterceptor singleton)
    {
        var interceptors = options?.FindExtension<CoreOptionsExtension>()?.Interceptors;

        return interceptors is not null &&
               interceptors.Any(attached => ReferenceEquals(attached, singleton));
    }
}
