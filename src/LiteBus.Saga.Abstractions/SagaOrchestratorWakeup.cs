using LiteBus.Events.Abstractions;

namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Wakes one held or failed orchestration pass after its retry delay.
/// </summary>
/// <param name="SagaDefinitionId">The saga definition identifier that owns the orchestration.</param>
/// <param name="CorrelationKey">The business key that identifies the saga instance to resume.</param>
/// <param name="TenantId">The optional tenant identifier that owns the saga instance.</param>
/// <remarks>
///     <c>EnableSaga</c> registers the wakeup outbox contract under <see cref="ContractName" />, so an application
///     registers no contract for it.
/// </remarks>
public sealed record SagaOrchestratorWakeup(
    string SagaDefinitionId,
    string CorrelationKey,
    string? TenantId = null) : IEvent
{
    /// <summary>
    ///     The framework contract name the wakeup travels under in the outbox.
    /// </summary>
    public const string ContractName = "litebus.saga-orchestrator-wakeup";
}
