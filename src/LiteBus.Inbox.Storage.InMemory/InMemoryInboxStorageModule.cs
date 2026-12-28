using System;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Inbox.Storage.InMemory;

/// <summary>
///     Registers the in-memory inbox store with the inbox module.
/// </summary>
/// <remarks>
///     One store instance serves every inbox store role, so writes, leases, and queries share one dictionary.
/// </remarks>
public sealed class InMemoryInboxStorageModule : IInboxStorageModule, IRequires<InboxModule>
{
    private readonly Action<InMemoryInboxStorageModuleBuilder> _builder;

    /// <summary>
    ///     Creates the module with the action that configures the in-memory inbox store.
    /// </summary>
    /// <param name="builder">Action that configures the store when the module builds.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public InMemoryInboxStorageModule(Action<InMemoryInboxStorageModuleBuilder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _builder = builder;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var moduleBuilder = new InMemoryInboxStorageModuleBuilder();
        _builder(moduleBuilder);

        var timeProvider = moduleBuilder.TimeProvider ?? TimeProvider.System;
        var store = new InMemoryInboxStore(moduleBuilder.Options, timeProvider);

        if (moduleBuilder.TimeProvider is not null)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(TimeProvider), timeProvider));
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxLeaseStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxStateWriter), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxDeadLetterStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxRetentionStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxDiagnosticsStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxMessageQuery), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxPurgeStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxProcessingStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxOperationsStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(InMemoryInboxStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IInboxWorkSignal), typeof(InboxPollingWorkSignal)));
    }
}
