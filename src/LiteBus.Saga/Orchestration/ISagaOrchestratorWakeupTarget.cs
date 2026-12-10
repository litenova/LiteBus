using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Resumes one orchestrator for a delivered <see cref="SagaOrchestratorWakeup" /> without its compile-time state and trigger types.
/// </summary>
internal interface ISagaOrchestratorWakeupTarget
{
    /// <summary>
    ///     Gets the saga definition identifier that owns the orchestration rows this target resumes.
    /// </summary>
    string SagaDefinitionId { get; }

    /// <summary>
    ///     Resumes the orchestration pass for one scheduled wakeup.
    /// </summary>
    /// <param name="wakeup">The wakeup message that names the saga instance to resume.</param>
    /// <param name="tenantId">The optional tenant identifier stored on the saga correlation.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the pass checkpoints, completes, or schedules its wakeup.</returns>
    Task ResumeAsync(SagaOrchestratorWakeup wakeup, string? tenantId, CancellationToken cancellationToken = default);
}
