namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Names the persisted progress of one orchestrator step inside <see cref="SagaOrchestration{TState}" />.
/// </summary>
public enum SagaStepStatus
{
    /// <summary>
    ///     The step has not run yet, or it ran before the definition changed and must run again.
    /// </summary>
    Pending = 0,

    /// <summary>
    ///     The step reported <see cref="StepOutcome.Completed" />. The runner skips it on every later pass.
    /// </summary>
    Completed = 1,

    /// <summary>
    ///     The step reported <see cref="StepOutcome.Held" />. The runner retries it after the scheduled wakeup.
    /// </summary>
    Held = 2,

    /// <summary>
    ///     The step reported <see cref="StepOutcome.Failed" /> or threw. The runner retries it after the scheduled wakeup.
    /// </summary>
    Failed = 3,

    /// <summary>
    ///     The step reported <see cref="StepOutcome.Faulted" />. The runner ended the saga as
    ///     <see cref="SagaStatus.Faulted" /> and never runs the step again.
    /// </summary>
    Faulted = 4,
}
