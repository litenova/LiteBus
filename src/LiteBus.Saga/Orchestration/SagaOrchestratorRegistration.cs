using LiteBus.Runtime.Abstractions;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Carries one orchestrator composition entry from <see cref="SagaModuleBuilder" /> to <see cref="SagaModule" /> for dependency registration.
/// </summary>
internal sealed class SagaOrchestratorRegistration
{
    private readonly string _sagaDefinitionId;

    private readonly Type _orchestratorType;

    private readonly object _orchestratorInstance;

    private readonly Type _stateType;

    private readonly Type _triggerType;

    private readonly Type _runnerType;

    private readonly Func<IServiceProvider, object> _runnerFactory;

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

    internal string SagaDefinitionId => _sagaDefinitionId;

    internal Type OrchestratorType => _orchestratorType;

    internal Type StateType => _stateType;

    internal Type TriggerType => _triggerType;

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
