using LiteBus.Runtime.Abstractions;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Carries one orchestrator composition entry from <see cref="SagaModuleBuilder" /> to <see cref="SagaModule" /> for dependency registration.
/// </summary>
internal sealed class SagaOrchestratorRegistration
{
    /// <summary>
    ///     The saga definition identifier that owns the orchestration rows.
    /// </summary>
    private readonly string _sagaDefinitionId;

    /// <summary>
    ///     The closed orchestrator type registered for application injection.
    /// </summary>
    private readonly Type _orchestratorType;

    /// <summary>
    ///     The orchestrator instance built at composition time from its parameterless constructor.
    /// </summary>
    private readonly object _orchestratorInstance;

    /// <summary>
    ///     The orchestrator state type the trigger handler closes over.
    /// </summary>
    private readonly Type _stateType;

    /// <summary>
    ///     The trigger message type the trigger handler closes over.
    /// </summary>
    private readonly Type _triggerType;

    /// <summary>
    ///     The closed runner type registered for application injection.
    /// </summary>
    private readonly Type _runnerType;

    /// <summary>
    ///     The factory that builds the closed runner from the composed container.
    /// </summary>
    private readonly Func<IServiceProvider, object> _runnerFactory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaOrchestratorRegistration" /> class.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the orchestration rows.</param>
    /// <param name="orchestratorType">The closed orchestrator type registered for application injection.</param>
    /// <param name="orchestratorInstance">The orchestrator instance built at composition time from its parameterless constructor.</param>
    /// <param name="stateType">The orchestrator state type the trigger handler closes over.</param>
    /// <param name="triggerType">The trigger message type the trigger handler closes over.</param>
    /// <param name="runnerType">The closed runner type registered for application injection.</param>
    /// <param name="runnerFactory">The factory that builds the closed runner from the composed container.</param>
    internal SagaOrchestratorRegistration(
        string sagaDefinitionId,
        Type orchestratorType,
        object orchestratorInstance,
        Type stateType,
        Type triggerType,
        Type runnerType,
        Func<IServiceProvider, object> runnerFactory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentNullException.ThrowIfNull(orchestratorType);
        ArgumentNullException.ThrowIfNull(orchestratorInstance);
        ArgumentNullException.ThrowIfNull(stateType);
        ArgumentNullException.ThrowIfNull(triggerType);
        ArgumentNullException.ThrowIfNull(runnerType);
        ArgumentNullException.ThrowIfNull(runnerFactory);

        _sagaDefinitionId = sagaDefinitionId;
        _orchestratorType = orchestratorType;
        _orchestratorInstance = orchestratorInstance;
        _stateType = stateType;
        _triggerType = triggerType;
        _runnerType = runnerType;
        _runnerFactory = runnerFactory;
    }

    /// <summary>
    ///     Gets the saga definition identifier that owns the orchestration rows.
    /// </summary>
    internal string SagaDefinitionId => _sagaDefinitionId;

    /// <summary>
    ///     Gets the closed orchestrator type registered for application injection.
    /// </summary>
    internal Type OrchestratorType => _orchestratorType;

    /// <summary>
    ///     Gets the orchestrator state type the trigger handler closes over.
    /// </summary>
    internal Type StateType => _stateType;

    /// <summary>
    ///     Gets the trigger message type the trigger handler closes over.
    /// </summary>
    internal Type TriggerType => _triggerType;

    /// <summary>
    ///     Gets the closed runner type registered for application injection.
    /// </summary>
    internal Type RunnerType => _runnerType;

    /// <summary>
    ///     Registers the orchestrator instance and its runner factory with the module dependency registry.
    /// </summary>
    /// <remarks>
    ///     The runner is scoped, not a singleton: its factory captures the saga store resolved from the calling
    ///     scope, and a scoped ambient-transaction store must come from that same scope. The trigger and wakeup
    ///     dispatch handlers are scoped and resolve the runner inside the dispatch scope, so the store they hand the
    ///     runner joins the scope transaction when one is open.
    /// </remarks>
    /// <param name="registry">The module dependency registry.</param>
    internal void RegisterServices(IDependencyRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register(new DependencyDescriptor(_orchestratorType, _orchestratorInstance));
        registry.Register(new DependencyDescriptor(_runnerType, _runnerFactory, InstanceLifetime.Scoped));
    }
}
