using System.Collections.Generic;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Messaging.Registry;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Correlation;
using LiteBus.Saga.Orchestration;
using Microsoft.Extensions.Logging;

namespace LiteBus.Saga;

/// <summary>
///     Registers saga services used by the inbox processor hook.
/// </summary>
public sealed class SagaModule : ICompositeModule
{
    /// <summary>
    ///     The saga configuration callback supplied at registration time.
    /// </summary>
    private readonly Action<SagaModuleBuilder> _configure;

    /// <summary>
    ///     The builder populated while the module graph declares children.
    /// </summary>
    private SagaModuleBuilder? _builder;

    /// <inheritdoc />
    public CompositeModuleBuildOrder BuildOrder => CompositeModuleBuildOrder.ChildrenFirst;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaModule" /> class.
    /// </summary>
    /// <param name="configure">The saga configuration callback.</param>
    public SagaModule(Action<SagaModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _configure = configure;
    }

    /// <inheritdoc />
    public void DeclareChildren(Action<IModule> registerChild)
    {
        ArgumentNullException.ThrowIfNull(registerChild);

        _builder = new SagaModuleBuilder();
        _configure(_builder);
        registerChild(_builder.CollectStorageModule());
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (_builder is null)
        {
            throw new Runtime.Abstractions.Exceptions.LiteBusConfigurationException(
                "SagaModule.Build was called without a prior DeclareChildren call. Register the module through IModuleRegistry.");
        }

        _builder.ValidateContractMappings();

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ISagaStateTypeRegistry),
            _builder.CollectStateTypeRegistry()));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ISagaCorrelationResolver),
            _builder.CollectCorrelationResolver()));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SagaExecutionContext),
            new SagaExecutionContext()));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(ISagaContext),
            static services => (ISagaContext) services.GetService(typeof(SagaExecutionContext))!,
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
            typeof(IProcessorEnvelopeHook),
            CreateProcessorHook,
            InstanceLifetime.Singleton));

        foreach (var orchestrator in _builder.CollectOrchestratorRegistrations())
        {
            orchestrator.RegisterServices(configuration.DependencyRegistry);
        }

        RegisterOrchestratorDispatch(configuration, _builder.CollectOrchestratorRegistrations());

        if (_builder.HasCorrelationRegistrations || _builder.HasOrchestrators)
        {
            var registry = configuration.DependencyRegistry;
            var hasCorrelations = _builder.HasCorrelationRegistrations;
            var hasOrchestrators = _builder.HasOrchestrators;

            configuration.RegisterCompositionValidation(() => ValidateSagaPorts(registry, hasCorrelations, hasOrchestrators));
        }
    }

    /// <summary>
    ///     Builds the singleton processor hook with a dispatch-scoped store proxy, so the hook never captures a scoped
    ///     saga store such as an ambient-transaction store.
    /// </summary>
    /// <param name="services">The provider the singleton hook is resolved from.</param>
    /// <returns>The processor hook.</returns>
    /// <exception cref="LiteBusDependencyResolutionException">Thrown when a required saga port is not registered.</exception>
    private static object CreateProcessorHook(IServiceProvider services)
    {
        var stateTypeRegistry = services.GetService(typeof(ISagaStateTypeRegistry)) as ISagaStateTypeRegistry
            ?? throw new LiteBusDependencyResolutionException(typeof(ISagaStateTypeRegistry));
        var correlationResolver = services.GetService(typeof(ISagaCorrelationResolver)) as ISagaCorrelationResolver
            ?? throw new LiteBusDependencyResolutionException(typeof(ISagaCorrelationResolver));
        var serializer = services.GetService(typeof(IMessageSerializer)) as IMessageSerializer
            ?? throw new LiteBusDependencyResolutionException(typeof(IMessageSerializer));
        var context = services.GetService(typeof(SagaExecutionContext)) as SagaExecutionContext
            ?? throw new LiteBusDependencyResolutionException(typeof(SagaExecutionContext));
        var contractReader = services.GetService(typeof(IContractReader)) as IContractReader
            ?? throw new LiteBusDependencyResolutionException(typeof(IContractReader));
        var logger = services.GetService(typeof(ILogger<SagaProcessorHook>))
            as ILogger<SagaProcessorHook>;

        return new SagaProcessorHook(
            new DispatchScopedSagaStore(services),
            stateTypeRegistry,
            correlationResolver,
            serializer,
            context,
            contractReader,
            logger);
    }

    /// <summary>
    ///     Registers the framework-owned dispatch handlers that drive registered step orchestrators, so a delivered
    ///     trigger or wakeup reaches its runner with no application handler.
    /// </summary>
    /// <param name="configuration">The module configuration.</param>
    /// <param name="orchestrators">The orchestrator registrations in the order their <c>AddOrchestrator</c> calls ran.</param>
    /// <remarks>
    ///     One closed trigger handler is registered per orchestrator and one wakeup handler serves every orchestrator,
    ///     mirroring how auditing registers its framework-owned completion handlers with the message registry and the
    ///     container. Each handler is registered with the container as scoped, the same lifetime the messaging module
    ///     gives handlers it discovers.
    /// </remarks>
    private static void RegisterOrchestratorDispatch(
        IModuleConfiguration configuration,
        IReadOnlyList<SagaOrchestratorRegistration> orchestrators)
    {
        if (orchestrators.Count == 0)
        {
            return;
        }

        var messageRegistry = configuration.GetOrCreateContext<IMessageRegistry>(MessageRegistryFactory.Create);

        Dictionary<string, Type> runnerTypes = new(StringComparer.Ordinal);

        foreach (var orchestrator in orchestrators)
        {
            var triggerHandlerType = typeof(SagaOrchestratorTriggerHandler<,>)
                .MakeGenericType(orchestrator.StateType, orchestrator.TriggerType);

            messageRegistry.Register(triggerHandlerType, TriggerSubscriberName(orchestrator.SagaDefinitionId));
            RegisterDispatchHandler(configuration.DependencyRegistry, triggerHandlerType);

            runnerTypes[orchestrator.SagaDefinitionId] = orchestrator.RunnerType;
        }

        messageRegistry.Register(typeof(SagaOrchestratorWakeupHandler));
        RegisterDispatchHandler(configuration.DependencyRegistry, typeof(SagaOrchestratorWakeupHandler));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(SagaOrchestratorWakeupRouter),
            new SagaOrchestratorWakeupRouter(runnerTypes)));
    }

    /// <summary>
    ///     Registers one framework-owned dispatch handler with the container when it is not registered yet.
    /// </summary>
    /// <param name="registry">The module dependency registry.</param>
    /// <param name="handlerType">The closed dispatch handler type.</param>
    /// <remarks>
    ///     The messaging module registers the handlers it knew about when it built. A handler added here after that
    ///     build needs the same scoped registration; the guard keeps an earlier messaging-module registration from
    ///     becoming a conflicting repeat.
    /// </remarks>
    private static void RegisterDispatchHandler(IDependencyRegistry registry, Type handlerType)
    {
        if (registry.Any(descriptor => descriptor.DependencyType == handlerType))
        {
            return;
        }

        registry.Register(new DependencyDescriptor(handlerType, handlerType, InstanceLifetime.Scoped));
    }

    /// <summary>
    ///     The subscriber name prefix for orchestrator trigger handlers.
    /// </summary>
    private const string TriggerSubscriberNamePrefix = "litebus.saga.";

    /// <summary>
    ///     Builds the stable subscriber name for one orchestrator trigger handler.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the orchestration rows.</param>
    /// <returns>The subscriber name derived from the saga definition identifier.</returns>
    /// <remarks>
    ///     The name derives from the saga definition identifier rather than the trigger message type, so two
    ///     orchestrators triggered by the same event never share a name and renaming a CLR type never changes the
    ///     name. The name travels as the explicit registration name because one generic handler type serves every
    ///     orchestrator and an attribute cannot carry a per-registration value.
    /// </remarks>
    private static string TriggerSubscriberName(string sagaDefinitionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);

        return $"{TriggerSubscriberNamePrefix}{sagaDefinitionId}";
    }

    /// <summary>
    ///     Throws when saga correlation or orchestration registrations have no matching runtime port registered.
    /// </summary>
    /// <param name="registry">The module dependency registry holding every module registration.</param>
    /// <param name="hasCorrelations">Whether a message business-key registration exists.</param>
    /// <param name="hasOrchestrators">Whether a step orchestrator was registered.</param>
    /// <exception cref="LiteBusConfigurationException">
    ///     Business-key registrations exist without an <see cref="IContractReader" />, or an orchestrator exists
    ///     without an <see cref="ISagaScheduler" />.
    /// </exception>
    /// <remarks>
    ///     The processor hook resolves business keys from the message body, and the orchestrator runner schedules
    ///     wakeups for held steps, so a composition that registers either without its port would degrade silently at
    ///     runtime. Failing the composition names the missing port and the module that provides it.
    /// </remarks>
    private static void ValidateSagaPorts(IDependencyRegistry registry, bool hasCorrelations, bool hasOrchestrators)
    {
        if (hasCorrelations && !registry.Any(descriptor => descriptor.DependencyType == typeof(IContractReader)))
        {
            throw new LiteBusConfigurationException(
                "Saga business-key correlation is registered but no IContractReader is available. " +
                "Compose the messaging module so message contracts can be resolved.");
        }

        if (hasOrchestrators && !registry.Any(descriptor => descriptor.DependencyType == typeof(ISagaScheduler)))
        {
            throw new LiteBusConfigurationException(
                "A saga step orchestrator is registered but no ISagaScheduler is available. " +
                "Enable the saga outbox integration so orchestrator wakeups can be scheduled.");
        }
    }
}
