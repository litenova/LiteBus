using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Resumes the step orchestrator that owns a delivered <see cref="SagaOrchestratorWakeup" />.
/// </summary>
/// <remarks>
///     One handler serves every orchestrator: it routes the wakeup through the runner whose saga definition identifier
///     matches and ignores a wakeup whose definition identifier no registered orchestrator owns. The tenant is read
///     from the wakeup payload when non-whitespace before falling back to the ambient saga correlation or the ambient
///     execution identity. The stable subscriber name lets per-handler outbox delivery address the wakeup independently
///     of this class name.
/// </remarks>
[SubscriberName("litebus.saga-orchestrator-wakeup")]
public sealed class SagaOrchestratorWakeupHandler : IEventHandler<SagaOrchestratorWakeup>
{
    /// <summary>
    ///     Gets the router that maps saga definition identifiers to closed runner types.
    /// </summary>
    private readonly SagaOrchestratorWakeupRouter _router;

    /// <summary>
    ///     Gets the provider used to resolve the routed runner from the composed container.
    /// </summary>
    private readonly IServiceProvider _services;

    /// <summary>
    ///     Gets the ambient saga context that carries the processed envelope tenant.
    /// </summary>
    private readonly ISagaContext _sagaContext;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaOrchestratorWakeupHandler" /> class.
    /// </summary>
    /// <param name="router">The router that maps saga definition identifiers to closed runner types.</param>
    /// <param name="services">The provider used to resolve the routed runner from the composed container.</param>
    /// <param name="sagaContext">The ambient saga context that carries the processed envelope tenant.</param>
    public SagaOrchestratorWakeupHandler(
        SagaOrchestratorWakeupRouter router,
        IServiceProvider services,
        ISagaContext sagaContext)
    {
        ArgumentNullException.ThrowIfNull(router);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(sagaContext);

        _router = router;
        _services = services;
        _sagaContext = sagaContext;
    }

    /// <inheritdoc />
    public Task HandleAsync(SagaOrchestratorWakeup message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!_router.TryGetRunnerType(message.SagaDefinitionId, out var runnerType) || runnerType is null)
        {
            return Task.CompletedTask;
        }

        if (_services.GetService(runnerType) is not ISagaOrchestratorWakeupTarget target)
        {
            return Task.CompletedTask;
        }

        var tenantId = !string.IsNullOrWhiteSpace(message.TenantId)
            ? message.TenantId
            : SagaDispatchTenant.Resolve(_sagaContext);

        return target.ResumeAsync(message, tenantId, cancellationToken);
    }
}
