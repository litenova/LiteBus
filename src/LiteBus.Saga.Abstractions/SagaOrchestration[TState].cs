using System.Collections.Generic;

namespace LiteBus.Saga.Abstractions;

/// <summary>
///     The persisted saga state for one orchestrated workflow. It wraps the orchestrator state so <typeparamref name="TState" /> stays free of runner fields.
/// </summary>
/// <typeparam name="TState">The orchestrator state type. It needs no parameterless constructor because the runner creates it through the orchestrator factory.</typeparam>
/// <param name="State">The orchestrator state mutated in place by each step.</param>
/// <param name="Steps">The step checkpoints keyed by step key. The runner skips steps already <see cref="SagaStepStatus.Completed" />.</param>
public sealed record SagaOrchestration<TState>(TState State, IReadOnlyList<SagaStepRecord> Steps)
    where TState : class
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaOrchestration{TState}" /> class with no state and no step checkpoints.
    /// </summary>
    /// <remarks>
    ///     The parameterless constructor exists only so the wrapper satisfies the saga store <c>new()</c> constraint for any
    ///     <typeparamref name="TState" /> without forcing one on the orchestrator state itself. The runner never persists this
    ///     empty shape: it always stores the state built by the orchestrator factory together with one checkpoint per step.
    /// </remarks>
    public SagaOrchestration()
        : this(null!, [])
    {
    }
}
