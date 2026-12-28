using System.Collections.Generic;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Routes a delivered <see cref="LiteBus.Saga.Abstractions.SagaOrchestratorWakeup" /> to the runner type that owns its saga definition.
/// </summary>
/// <remarks>
///     Construction is framework-owned; instances are resolved by the wakeup handler.
/// </remarks>
public sealed class SagaOrchestratorWakeupRouter
{
    private readonly IReadOnlyDictionary<string, Type> _runnerTypes;

    /// <summary>
    ///     Creates a router from runner types keyed by saga definition identifier.
    /// </summary>
    /// <param name="runnerTypes">The closed runner types keyed by saga definition identifier.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="runnerTypes" /> is <see langword="null" />.
    /// </exception>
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
