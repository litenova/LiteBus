using System;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Runtime.Abstractions;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.OutboxIntegration;

/// <summary>
///     Registers the outbox saga scope pre-handler, the scheduled wakeup suppression hook, and the saga scheduler.
/// </summary>
public sealed class SagaOutboxModule : IModule, IRequires<MessageModule>
{
    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SagaOutboxEventScopePreHandler),
            typeof(SagaOutboxEventScopePreHandler),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
            typeof(IProcessorEnvelopeHook),
            typeof(SagaOutboxEventScopePreHandler),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ISagaScheduler),
            typeof(SagaScheduler),
            InstanceLifetime.Singleton));

        var messageRegistry = configuration.GetContext<IMessageRegistry>();
        messageRegistry.Register(typeof(SagaOutboxEventScopePreHandler));
    }
}
