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
/// <remarks>
///     The store is scoped: each resolved instance captures the application context registered in the resolving
///     scope as its ambient context, so saga writes join that scope's open transaction and commit atomically with
///     the caller's other changes. When the capturing scope has no open transaction, or no application context is
///     registered, the store uses contexts from <see cref="IDbContextFactory{TContext}" /> as before. Callers that
///     need the store outside a request or dispatch scope resolve it from a dispatch scope instead of the root
///     provider.
/// </remarks>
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
                var ambientContext = serviceProvider.GetService(typeof(TContext)) as TContext;

                return new EfCoreSagaStore<TContext>(factory, serializer, options, clock, ambientContext);
            },
            InstanceLifetime.Scoped));
    }
}
