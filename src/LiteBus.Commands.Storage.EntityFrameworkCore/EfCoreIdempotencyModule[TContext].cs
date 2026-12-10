using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Registers the Entity Framework Core command idempotency store as a child of <see cref="CommandModule" />.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="IIdempotencyDbContext" />.</typeparam>
public sealed class EfCoreIdempotencyModule<TContext> : IModule, IRequires<CommandModule>
    where TContext : DbContext, IIdempotencyDbContext
{
    /// <summary>
    ///     The validated idempotency store options captured at registration time.
    /// </summary>
    private readonly EntityFrameworkCoreIdempotencyStoreOptions _options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreIdempotencyModule{TContext}" /> class.
    /// </summary>
    /// <param name="options">The store configuration options.</param>
    public EfCoreIdempotencyModule(EntityFrameworkCoreIdempotencyStoreOptions options)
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
            typeof(EntityFrameworkCoreIdempotencyStoreOptions),
            options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IIdempotencyStore),
            serviceProvider =>
            {
                var dbContext = serviceProvider.GetService(typeof(TContext)) as TContext;
                var factory = serviceProvider.GetService(typeof(IDbContextFactory<TContext>)) as IDbContextFactory<TContext>;
                var timeProvider = serviceProvider.GetService(typeof(TimeProvider)) as TimeProvider;

                if (dbContext is null && factory is null)
                {
                    throw new LiteBusDependencyResolutionException(typeof(TContext));
                }

                return new EfCoreIdempotencyStore<TContext>(dbContext, factory, options, timeProvider);
            },
            InstanceLifetime.Scoped));
    }
}
