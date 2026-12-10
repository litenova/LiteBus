namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Reports how one orchestrator step ended. The runner checkpoints the step, persists the saga status, and schedules a wakeup from this outcome.
/// </summary>
public abstract record StepOutcome
{
    /// <summary>
    ///     The step finished its participant command. The runner marks the step completed and checkpoints it.
    /// </summary>
    public sealed record Completed : StepOutcome;

    /// <summary>
    ///     The participant command is waiting on an external condition. The runner holds the saga and schedules a wakeup after the retry delay.
    /// </summary>
    /// <param name="Reason">The stable code that names why the step is held, persisted as the saga status reason.</param>
    /// <param name="RetryAfter">The non-negative delay after which the runner wakes the saga to retry the step.</param>
    public sealed record Held(string Reason, TimeSpan RetryAfter) : StepOutcome;

    /// <summary>
    ///     The participant command failed transiently. The runner holds the saga and schedules a wakeup after the retry delay.
    /// </summary>
    /// <param name="Error">The failure that stopped the step, used for logging and diagnostics.</param>
    /// <param name="RetryAfter">The non-negative delay after which the runner wakes the saga to retry the step.</param>
    public sealed record Failed(Exception Error, TimeSpan RetryAfter) : StepOutcome;

    /// <summary>
    ///     The participant command ended the saga with a failure. The runner persists
    ///     <see cref="SagaStatus.Faulted" /> with the reason, cancels any scheduled wakeup, and stops: a faulted
    ///     saga is terminal and accepts no further messages.
    /// </summary>
    /// <param name="Error">The failure that ended the saga, used for logging and diagnostics.</param>
    /// <param name="Reason">
    ///     The optional stable code that names why the saga faulted, persisted as the saga status reason. When
    ///     <see langword="null" /> or blank, the runner falls back to the error message.
    /// </param>
    public sealed record Faulted(Exception Error, string? Reason = null) : StepOutcome;
}
