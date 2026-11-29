using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Saga.Storage.EntityFrameworkCore;

/// <summary>
///     Registers the Entity Framework Core durable saga store for <see cref="SagaModuleBuilder" />.
/// </summary>
/// <typeparam name="TContext">The application database context type implementing <see cref="ISagaDbContext" />.</typeparam>
public sealed class EfCoreSagaModule<TContext> : ISagaStorageModule
    where TContext : DbContext, ISagaDbContext
{
    /// <summary>
    ///     The validated saga store options captured at registration time.
    /// </summary>
    private readonly EntityFrameworkCoreSagaStoreOptions _options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreSagaModule{TContext}" /> class.
    /// </summary>
    /// <param name="options">The saga store options.</param>
    public EfCoreSagaModule(EntityFrameworkCoreSagaStoreOptions options)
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
            typeof(EntityFrameworkCoreSagaStoreOptions),
            options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ISagaStore),
            serviceProvider =>
            {
                var factory = serviceProvider.GetService(typeof(IDbContextFactory<TContext>)) as IDbContextFactory<TContext>
                    ?? throw new LiteBusDependencyResolutionException(typeof(IDbContextFactory<TContext>));

                var serializer = serviceProvider.GetService(typeof(IMessageSerializer)) as IMessageSerializer
                    ?? throw new LiteBusDependencyResolutionException(typeof(IMessageSerializer));

                var clock = serviceProvider.GetService(typeof(TimeProvider)) as TimeProvider;

                return new EfCoreSagaStore<TContext>(factory, serializer, options, clock);
            },
            InstanceLifetime.Singleton));
    }
}
