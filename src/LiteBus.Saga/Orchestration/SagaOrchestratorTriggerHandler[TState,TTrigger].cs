using LiteBus.Events.Abstractions;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Starts or resumes one step orchestrator when its trigger event delivers.
/// </summary>
/// <typeparam name="TState">The orchestrator state type.</typeparam>
/// <typeparam name="TTrigger">The message type that starts or resumes the orchestrated workflow.</typeparam>
/// <remarks>
///     The framework registers one closed handler per <c>AddOrchestrator</c> call, so an application handler is never
///     needed: the trigger the outbox delivers, or the event mediator publishes, reaches the runner directly. The
///     tenant is read from the ambient saga correlation the processor hook stored for the processed envelope, or from
///     the ambient execution identity when the trigger arrives without an envelope.
/// </remarks>
public sealed class SagaOrchestratorTriggerHandler<TState, TTrigger> : IEventHandler<TTrigger>
    where TState : class
    where TTrigger : notnull
{
    /// <summary>
    ///     Gets the runner that executes the orchestration pass for the trigger.
    /// </summary>
    private readonly SagaOrchestratorRunner<TState, TTrigger> _runner;

    /// <summary>
    ///     Gets the ambient saga context that carries the processed envelope tenant.
    /// </summary>
    private readonly ISagaContext _sagaContext;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaOrchestratorTriggerHandler{TState, TTrigger}" /> class.
    /// </summary>
    /// <param name="runner">The runner that executes the orchestration pass for the trigger.</param>
    /// <param name="sagaContext">The ambient saga context that carries the processed envelope tenant.</param>
    public SagaOrchestratorTriggerHandler(
        SagaOrchestratorRunner<TState, TTrigger> runner,
        ISagaContext sagaContext)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(sagaContext);

        _runner = runner;
        _sagaContext = sagaContext;
    }

    /// <inheritdoc />
    public Task HandleAsync(TTrigger message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return _runner.RunTriggerAsync(message, SagaDispatchTenant.Resolve(_sagaContext), cancellationToken);
    }
}
