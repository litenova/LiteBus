using LiteBus.Events.Abstractions;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Starts or resumes one step orchestrator when its trigger event delivers.
/// </summary>
/// <typeparam name="TState">The orchestrator state type.</typeparam>
/// <typeparam name="TTrigger">The message type that starts or resumes the orchestrated workflow.</typeparam>
/// <remarks>
///     One closed handler is registered per <c>AddOrchestrator</c> call; no application handler is needed. The tenant
///     comes from the ambient saga correlation stored for the processed envelope, or from the ambient execution
///     identity when the trigger arrives without an envelope.
/// </remarks>
public sealed class SagaOrchestratorTriggerHandler<TState, TTrigger> : IEventHandler<TTrigger>
    where TState : class
    where TTrigger : notnull
{
    private readonly SagaOrchestratorRunner<TState, TTrigger> _runner;

    private readonly ISagaContext _sagaContext;

    /// <summary>
    ///     Creates a trigger handler that runs the orchestrator pass for each delivered trigger.
    /// </summary>
    /// <param name="runner">The runner that executes the orchestration pass for the trigger.</param>
    /// <param name="sagaContext">The ambient saga context that carries the processed envelope tenant.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="runner" /> or <paramref name="sagaContext" /> is <see langword="null" />.
    /// </exception>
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
