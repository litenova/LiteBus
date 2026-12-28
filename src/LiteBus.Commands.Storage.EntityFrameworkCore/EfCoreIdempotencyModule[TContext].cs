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
    private readonly EntityFrameworkCoreIdempotencyStoreOptions _options;

    /// <summary>
    ///     Creates the module with validated idempotency store options.
    /// </summary>
    /// <param name="options">Table, claim timeout, and provider options for the idempotency store.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><see cref="EntityFrameworkCoreIdempotencyStoreOptions.TableName" /> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="EntityFrameworkCoreIdempotencyStoreOptions.ClaimTimeout" /> is zero or negative.</exception>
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
