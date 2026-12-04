using System.Collections.Generic;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Routes a delivered <see cref="LiteBus.Saga.Abstractions.SagaOrchestratorWakeup" /> to the runner type that owns its saga definition.
/// </summary>
/// <remarks>
///     The wakeup handler takes the router as a constructor dependency, so the router is public while its
///     construction stays framework-owned.
/// </remarks>
public sealed class SagaOrchestratorWakeupRouter
{
    /// <summary>
    ///     The closed runner types keyed by the saga definition identifier that owns their orchestration rows.
    /// </summary>
    private readonly IReadOnlyDictionary<string, Type> _runnerTypes;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaOrchestratorWakeupRouter" /> class.
    /// </summary>
    /// <param name="runnerTypes">The closed runner types keyed by saga definition identifier.</param>
    internal SagaOrchestratorWakeupRouter(IReadOnlyDictionary<string, Type> runnerTypes)
    {
        ArgumentNullException.ThrowIfNull(runnerTypes);
        _runnerTypes = runnerTypes;
    }

    /// <summary>
    ///     Finds the closed runner type that owns one saga definition identifier.
    /// </summary>
    /// <param name="sagaDefinitionId">The saga definition identifier named by the wakeup.</param>
    /// <param name="runnerType">When this method returns, the closed runner type when one is registered; otherwise, <see langword="null" />.</param>
    /// <returns>
    ///     <see langword="true" /> when an orchestrator owns the saga definition; otherwise, <see langword="false" /> and
    ///     the wakeup is ignored.
    /// </returns>
    internal bool TryGetRunnerType(string sagaDefinitionId, out Type? runnerType)
    {
        return _runnerTypes.TryGetValue(sagaDefinitionId, out runnerType);
    }
}
