using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Saga;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.OutboxIntegration;

/// <summary>
///     Re-attaches outbox saga scope before event handlers run and suppresses scheduled wakeups that must not deliver.
/// </summary>
/// <remarks>
///     <para>
///         The event half mirrors the inbox command scope pre-handler: outbox in-process dispatch publishes inside a
///         fresh root mediation, so the saga scope the processor hook opened is re-attached from the dispatch context
///         the dispatcher stamped into mediation items. The hook half suppresses a scheduled wakeup whose saga already
///         ended terminally. Superseded and cancelled keys never reach dispatch because the scheduler removes their rows, so
///         the hook only decides the terminal case.
///     </para>
/// </remarks>
internal sealed class SagaOutboxEventScopePreHandler : IEventPreHandler, IProcessorEnvelopeHook
{
    /// <summary>
    ///     Tracks durable messages whose scheduled wakeup was suppressed so the dispatcher is not invoked again.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _suppressedDispatches = new();

    /// <summary>
    ///     Gets the ambient saga context exposed to handlers.
    /// </summary>
    private readonly SagaExecutionContext _context;

    /// <summary>
    ///     Gets the durable saga store read to decide wakeup suppression.
    /// </summary>
    private readonly ISagaStore _sagaStore;

    /// <summary>
    ///     Gets the registry that maps saga definition identifiers to state types.
    /// </summary>
    private readonly ISagaStateTypeRegistry _stateTypeRegistry;

    /// <summary>
    ///     Gets the serializer used to read the wakeup payload that names the saga instance.
    /// </summary>
    private readonly IMessageSerializer _serializer;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaOutboxEventScopePreHandler" /> class.
    /// </summary>
    /// <param name="context">The ambient saga context exposed to handlers.</param>
    /// <param name="sagaStore">The durable saga store read to decide wakeup suppression.</param>
    /// <param name="stateTypeRegistry">The registry that maps saga definition identifiers to state types.</param>
    /// <param name="serializer">The serializer used to read the wakeup payload.</param>
    public SagaOutboxEventScopePreHandler(
        SagaExecutionContext context,
        ISagaStore sagaStore,
        ISagaStateTypeRegistry stateTypeRegistry,
        IMessageSerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(sagaStore);
        ArgumentNullException.ThrowIfNull(stateTypeRegistry);
        ArgumentNullException.ThrowIfNull(serializer);

        _context = context;
        _sagaStore = sagaStore;
        _stateTypeRegistry = stateTypeRegistry;
        _serializer = serializer;
    }

    /// <inheritdoc />
    public Task PreHandleAsync(IEvent message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!AmbientExecutionContext.HasCurrent)
        {
            return Task.CompletedTask;
        }

        if (!OutboxDispatchContext.TryGet(AmbientExecutionContext.Current.Items, out var dispatch))
        {
            return Task.CompletedTask;
        }

        _context.TryAttach(dispatch.EnvelopeId);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task BeforeDispatchAsync(IProcessorEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (string.Equals(envelope.ContractName, SagaOrchestratorWakeup.ContractName, StringComparison.Ordinal))
        {
            if (await IsTerminalWakeupAsync(envelope, cancellationToken).ConfigureAwait(false))
            {
                _suppressedDispatches[envelope.MessageId] = 0;
            }

            return;
        }

        if (!SagaScheduleMarker.IsScheduledWakeup(envelope.CausationId))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(envelope.CorrelationId))
        {
            return;
        }

        var sagaDefinitionId = _stateTypeRegistry.ResolveDefinitionId(envelope.ContractName);

        if (sagaDefinitionId is null)
        {
            return;
        }

        var stateType = _stateTypeRegistry.ResolveStateType(sagaDefinitionId);

        if (stateType is null)
        {
            return;
        }

        var terminal = await SagaInstanceLoader.IsTerminalAsync(
                _sagaStore,
                stateType,
                new SagaCorrelation
                {
                    CorrelationId = envelope.CorrelationId,
                    SagaDefinitionId = sagaDefinitionId,
                    TenantId = envelope.TenantId
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (terminal)
        {
            _suppressedDispatches[envelope.MessageId] = 0;
        }
    }

    /// <summary>
    ///     Determines whether the saga instance named by one orchestrator wakeup payload already ended terminally.
    /// </summary>
    /// <param name="envelope">The processor envelope carrying the wakeup payload.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns><see langword="true" /> when the payload names a completed or faulted saga instance.</returns>
    /// <remarks>
    ///     The wakeup contract name and the envelope correlation identify the wakeup delivery, not the saga: the
    ///     definition and correlation lived in the payload are the saga identity, so they are read from the payload.
    ///     A payload that cannot be read proves nothing terminal, so the wakeup delivers and the runner's own
    ///     terminal guard stops it; the broad catch stays because the serializer surfaces several exception types for
    ///     malformed payloads and none of them may fail the dispatch. Cancellation is never swallowed.
    /// </remarks>
    private async Task<bool> IsTerminalWakeupAsync(IProcessorEnvelope envelope, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(envelope.Payload))
        {
            return false;
        }

        SagaOrchestratorWakeup? wakeup;

        try
        {
            var message = await _serializer
                .DeserializeAsync(typeof(SagaOrchestratorWakeup), envelope.Payload, cancellationToken)
                .ConfigureAwait(false);
            wakeup = message as SagaOrchestratorWakeup;
        }
        catch (Exception payloadFault) when (payloadFault is not OperationCanceledException)
        {
            return false;
        }

        if (wakeup is null ||
            string.IsNullOrWhiteSpace(wakeup.SagaDefinitionId) ||
            string.IsNullOrWhiteSpace(wakeup.CorrelationKey))
        {
            return false;
        }

        var stateType = _stateTypeRegistry.ResolveStateType(wakeup.SagaDefinitionId);

        if (stateType is null)
        {
            return false;
        }

        return await SagaInstanceLoader.IsTerminalAsync(
                _sagaStore,
                stateType,
                new SagaCorrelation
                {
                    CorrelationId = wakeup.CorrelationKey,
                    SagaDefinitionId = wakeup.SagaDefinitionId,
                    TenantId = envelope.TenantId
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public bool ShouldDispatch(IProcessorEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return !_suppressedDispatches.TryRemove(envelope.MessageId, out _);
    }

    /// <inheritdoc />
    public void AbandonDispatchScope(IProcessorEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        _suppressedDispatches.TryRemove(envelope.MessageId, out _);
    }

    /// <inheritdoc />
    public Task AfterDispatchAsync(IProcessorEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        return Task.CompletedTask;
    }
}
