using System;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga;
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
            CreatePreHandler,
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
            typeof(IProcessorEnvelopeHook),
            CreatePreHandler,
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ISagaScheduler),
            typeof(SagaScheduler),
            InstanceLifetime.Singleton));

        var messageRegistry = configuration.GetContext<IMessageRegistry>();
        messageRegistry.Register(typeof(SagaOutboxEventScopePreHandler));
    }

    /// <summary>
    ///     Builds the singleton pre-handler with a dispatch-scoped store proxy, so it never captures a scoped saga
    ///     store such as an ambient-transaction store.
    /// </summary>
    /// <param name="services">The provider the singleton pre-handler is resolved from.</param>
    /// <returns>The pre-handler.</returns>
    /// <exception cref="LiteBusDependencyResolutionException">Thrown when a required saga port is not registered.</exception>
    private static object CreatePreHandler(IServiceProvider services)
    {
        var context = services.GetService(typeof(SagaExecutionContext)) as SagaExecutionContext
            ?? throw new LiteBusDependencyResolutionException(typeof(SagaExecutionContext));
        var stateTypeRegistry = services.GetService(typeof(ISagaStateTypeRegistry)) as ISagaStateTypeRegistry
            ?? throw new LiteBusDependencyResolutionException(typeof(ISagaStateTypeRegistry));
        var serializer = services.GetService(typeof(IMessageSerializer)) as IMessageSerializer
            ?? throw new LiteBusDependencyResolutionException(typeof(IMessageSerializer));

        return new SagaOutboxEventScopePreHandler(
            context,
            new DispatchScopedSagaStore(services),
            stateTypeRegistry,
            serializer);
    }
}
