using System.Collections.Generic;
using LiteBus.Commands.Abstractions;

namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Drives one multi-step saga workflow that invokes participant commands through the command mediator.
/// </summary>
/// <typeparam name="TState">The orchestrator state type. It carries no runner fields; the runner persists it inside <see cref="SagaOrchestration{TState}" />.</typeparam>
/// <typeparam name="TTrigger">The message type that starts or resumes the orchestrated workflow.</typeparam>
public interface ISagaOrchestrator<TState, TTrigger>
    where TState : class
{
    /// <summary>
    ///     Gets the stable saga definition identifier that owns the orchestration rows.
    /// </summary>
    string SagaDefinitionId { get; }

    /// <summary>
    ///     Extracts the business key that identifies the saga instance from one trigger message.
    /// </summary>
    /// <param name="trigger">The trigger message that starts or resumes the workflow.</param>
    /// <returns>The non-blank business key stored as the saga correlation identifier.</returns>
    string CorrelationKey(TTrigger trigger);

    /// <summary>
    ///     Creates the initial orchestrator state for one trigger message.
    /// </summary>
    /// <param name="trigger">The trigger message that starts the workflow.</param>
    /// <returns>The initial state snapshot stored with the new saga instance.</returns>
    TState CreateInitialState(TTrigger trigger);

    /// <summary>
    ///     Gets the workflow steps in registration order. The runner orders them by <see cref="SagaStep{TState}.After" /> and runs a step only when every step it runs after is completed.
    /// </summary>
    IReadOnlyList<SagaStep<TState>> Steps { get; }

    /// <summary>
    ///     Runs once after every step reports <see cref="StepOutcome.Completed" />.
    /// </summary>
    /// <param name="state">The orchestrator state after the final step checkpoint.</param>
    /// <param name="commands">The command mediator used to send the completion command.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the completion command is sent.</returns>
    Task CompleteAsync(TState state, ICommandMediator commands, CancellationToken cancellationToken);
}
