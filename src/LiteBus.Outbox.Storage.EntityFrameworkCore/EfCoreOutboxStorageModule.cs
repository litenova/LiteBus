using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox;
using LiteBus.Outbox.DomainEvents;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.EntityFrameworkCore.DomainEvents;
using LiteBus.Outbox.Storage.EntityFrameworkCore.Startup;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Runtime.Abstractions.Extensions;

namespace LiteBus.Outbox.Storage.EntityFrameworkCore;

/// <summary>
///     Registers the Entity Framework Core outbox store with LiteBus dependency injection.
/// </summary>
public sealed class EfCoreOutboxStorageModule : IOutboxStorageModule, IRequires<OutboxModule>
{
    private readonly Action<EfCoreOutboxStorageModuleBuilder> _builder;

    /// <summary>
    ///     Creates an outbox storage module configured by <paramref name="builder" />.
    /// </summary>
    /// <param name="builder">The module configuration action applied during <c>Build</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public EfCoreOutboxStorageModule(Action<EfCoreOutboxStorageModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new EfCoreOutboxStorageModuleBuilder();
        _builder(moduleBuilder);

        if (moduleBuilder.DbContextType is null)
        {
            throw new DurableStorageConfigurationException(
                "An outbox database context must be configured. Call UseDbContext<TContext>() on the EF Core outbox storage builder.");
        }

        if (moduleBuilder is { RequireTransactionalSetup: true, RegisterSaveChangesInterceptor: false })
        {
            throw new DurableStorageConfigurationException(
                "EnforceTransactionalSetup() is enabled but EnableSaveChangesInterceptor() was not called. " +
                "Call EnableSaveChangesInterceptor() on the EF Core outbox storage builder and add " +
                "optionsBuilder.AddLiteBusOutboxInterceptor(interceptor) to your DbContext configuration. " +
                "See https://litebus.io/docs/reliable-messaging/outbox for the complete transactional setup.");
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(EntityFrameworkCoreOutboxStoreOptions),
            moduleBuilder.Options));

        if (moduleBuilder.RegisterSaveChangesInterceptor)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(LiteBusOutboxSaveChangesInterceptor),
                _ => new LiteBusOutboxSaveChangesInterceptor(),
                InstanceLifetime.Singleton));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IEfCoreOutboxDbContextFactory),
            serviceProvider => CreateDbContextFactory(serviceProvider, moduleBuilder.DbContextType),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(EfCoreOutboxStore),
            serviceProvider => CreateStore(serviceProvider, moduleBuilder),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxLeaseStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxTargetedLeaseStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxStateWriter),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxDeadLetterStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxRetentionStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxDiagnosticsStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxMessageQuery),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxPurgeStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxProcessingStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxOperationsStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransactionalOutboxStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreOutboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxWorkSignal),
            typeof(OutboxPollingWorkSignal)));

        configuration.RegisterStartupTask(
            typeof(EfCoreOutboxDbContextStartupCheck<>).MakeGenericType(moduleBuilder.DbContextType));

        if (moduleBuilder.RegisterSaveChangesInterceptor)
        {
            // The open-generic guard is registered first: containers resolve the closed binding below for the
            // configured context and only fall back to the guard for a context with no UseDbContext<TContext>() call.
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(ITransactionalOutbox<>),
                typeof(UnconfiguredTransactionalOutbox<>),
                InstanceLifetime.Scoped));

            var transactionalOutboxType = typeof(ITransactionalOutbox<>).MakeGenericType(moduleBuilder.DbContextType);

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                transactionalOutboxType,
                serviceProvider => CreateTransactionalOutbox(serviceProvider, moduleBuilder),
                InstanceLifetime.Scoped));

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(ITransactionalOutbox),
                serviceProvider => CreateTransactionalOutboxAdapter(serviceProvider, moduleBuilder),
                InstanceLifetime.Scoped));
        }

        if (moduleBuilder.RegisterDomainEventHarvester)
        {
            configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
                typeof(IDomainEventHarvester),
                serviceProvider => CreateDomainEventHarvester(serviceProvider, moduleBuilder),
                InstanceLifetime.Scoped));
        }
    }

    private static object CreateDomainEventHarvester(
        IServiceProvider serviceProvider,
        EfCoreOutboxStorageModuleBuilder moduleBuilder)
    {
        var dbContext = serviceProvider.GetRequiredService(moduleBuilder.DbContextType!);
        var harvesterType = typeof(EfCoreDomainEventHarvester<>).MakeGenericType(moduleBuilder.DbContextType!);

        return Activator.CreateInstance(
            harvesterType,
            dbContext,
            serviceProvider.GetRequiredService<DomainEventAccessors>())!;
    }

    private static object CreateTransactionalOutbox(
        IServiceProvider serviceProvider,
        EfCoreOutboxStorageModuleBuilder moduleBuilder)
    {
        var dbContext = serviceProvider.GetRequiredService(moduleBuilder.DbContextType!);
        var transactionalOutboxType = typeof(TransactionalOutbox<>).MakeGenericType(moduleBuilder.DbContextType!);

        return Activator.CreateInstance(
            transactionalOutboxType,
            serviceProvider.GetRequiredService<LiteBusOutboxSaveChangesInterceptor>(),
            dbContext,
            serviceProvider.GetRequiredService<IOutboxEnvelopeFactory>())!;
    }

    private static object CreateTransactionalOutboxAdapter(
        IServiceProvider serviceProvider,
        EfCoreOutboxStorageModuleBuilder moduleBuilder)
    {
        var transactionalOutboxType = typeof(ITransactionalOutbox<>).MakeGenericType(moduleBuilder.DbContextType!);
        var inner = serviceProvider.GetRequiredService(transactionalOutboxType);
        var adapterType = typeof(TransactionalOutboxAdapter<>).MakeGenericType(moduleBuilder.DbContextType!);

        return Activator.CreateInstance(adapterType, inner)!;
    }

    private static EfCoreOutboxStore CreateStore(
        IServiceProvider serviceProvider,
        EfCoreOutboxStorageModuleBuilder moduleBuilder)
    {
        return new EfCoreOutboxStore(
            serviceProvider.GetRequiredService<IEfCoreOutboxDbContextFactory>(),
            moduleBuilder.Options,
            serviceProvider.GetService(typeof(TimeProvider)) as TimeProvider);
    }

    private static object CreateDbContextFactory(IServiceProvider serviceProvider, Type? dbContextType)
    {
        var contextType = dbContextType ?? throw new DurableStorageConfigurationException(
            "An outbox database context must be configured before the context factory is created.");
        var factoryContract = typeof(Microsoft.EntityFrameworkCore.IDbContextFactory<>).MakeGenericType(contextType);
        var factory = serviceProvider.GetRequiredService(factoryContract);
        var adapterType = typeof(EfCoreOutboxDbContextFactory<>).MakeGenericType(contextType);

        return Activator.CreateInstance(adapterType, factory)!;
    }
}
