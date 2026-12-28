using System;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.EntityFrameworkCore.Startup;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Runtime.Abstractions.Extensions;

namespace LiteBus.Inbox.Storage.EntityFrameworkCore;

/// <summary>
///     Registers the Entity Framework Core inbox store, its context factory, and its startup check as a child of
///     <see cref="InboxModule" />.
/// </summary>
public sealed class EfCoreInboxStorageModule : IInboxStorageModule, IRequires<InboxModule>
{
    private readonly Action<EfCoreInboxStorageModuleBuilder> _builder;

    /// <summary>
    ///     Creates the module from the action that configures the inbox database context type and store options.
    /// </summary>
    /// <param name="builder">Action that configures the inbox storage builder at module build time.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public EfCoreInboxStorageModule(Action<EfCoreInboxStorageModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new EfCoreInboxStorageModuleBuilder();
        _builder(moduleBuilder);

        if (moduleBuilder.DbContextType is null)
        {
            throw new DurableStorageConfigurationException(
                "An inbox database context must be configured. Call UseDbContext<TContext>() on the EF Core inbox storage builder.");
        }

        if (moduleBuilder is { RequireTransactionalSetup: true, RegisterSaveChangesInterceptor: false })
        {
            throw new DurableStorageConfigurationException(
                "EnforceTransactionalSetup() is enabled but EnableSaveChangesInterceptor() was not called. " +
                "Call EnableSaveChangesInterceptor() on the EF Core inbox storage builder and add " +
                "optionsBuilder.AddLiteBusInboxInterceptor(interceptor) to your DbContext configuration. " +
                "See https://litebus.io/docs/reliable-messaging/inbox for the complete transactional setup.");
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(EntityFrameworkCoreInboxStoreOptions),
            moduleBuilder.Options));

        if (moduleBuilder.RegisterSaveChangesInterceptor)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(LiteBusInboxSaveChangesInterceptor),
                _ => new LiteBusInboxSaveChangesInterceptor(),
                InstanceLifetime.Singleton));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IEfCoreInboxDbContextFactory),
            serviceProvider => CreateDbContextFactory(serviceProvider, moduleBuilder.DbContextType),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(EfCoreInboxStore),
            serviceProvider => CreateStore(serviceProvider, moduleBuilder),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxLeaseStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxStateWriter),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxDeadLetterStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxRetentionStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxDiagnosticsStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxMessageQuery),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxPurgeStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxProcessingStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxOperationsStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ITransactionalInboxStore),
            serviceProvider => serviceProvider.GetRequiredService<EfCoreInboxStore>(),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxWorkSignal),
            typeof(InboxPollingWorkSignal)));

        configuration.RegisterStartupTask(
            typeof(EfCoreInboxDbContextStartupCheck<>).MakeGenericType(moduleBuilder.DbContextType));

        if (moduleBuilder.RegisterSaveChangesInterceptor)
        {
            var transactionalInboxType = typeof(ITransactionalInbox<>).MakeGenericType(moduleBuilder.DbContextType);

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                transactionalInboxType,
                serviceProvider => CreateTransactionalInbox(serviceProvider, moduleBuilder),
                InstanceLifetime.Scoped));
        }
    }

    private static object CreateTransactionalInbox(
        IServiceProvider serviceProvider,
        EfCoreInboxStorageModuleBuilder moduleBuilder)
    {
        var dbContext = serviceProvider.GetRequiredService(moduleBuilder.DbContextType!);
        var transactionalInboxType = typeof(TransactionalInbox<>).MakeGenericType(moduleBuilder.DbContextType!);

        return Activator.CreateInstance(
            transactionalInboxType,
            serviceProvider.GetRequiredService<LiteBusInboxSaveChangesInterceptor>(),
            dbContext,
            serviceProvider.GetRequiredService<IInboxEnvelopeFactory>())!;
    }

    private static EfCoreInboxStore CreateStore(
        IServiceProvider serviceProvider,
        EfCoreInboxStorageModuleBuilder moduleBuilder)
    {
        return new EfCoreInboxStore(
            serviceProvider.GetRequiredService<IEfCoreInboxDbContextFactory>(),
            moduleBuilder.Options,
            serviceProvider.GetService(typeof(TimeProvider)) as TimeProvider);
    }

    private static object CreateDbContextFactory(IServiceProvider serviceProvider, Type? dbContextType)
    {
        var contextType = dbContextType ?? throw new DurableStorageConfigurationException(
            "An inbox database context must be configured before the context factory is created.");
        var factoryContract = typeof(Microsoft.EntityFrameworkCore.IDbContextFactory<>).MakeGenericType(contextType);
        var factory = serviceProvider.GetRequiredService(factoryContract);
        var adapterType = typeof(EfCoreInboxDbContextFactory<>).MakeGenericType(contextType);

        return Activator.CreateInstance(adapterType, factory)!;
    }
}
