using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Correlation;
using Microsoft.Extensions.Logging;

namespace LiteBus.Saga;

/// <summary>
///     Loads and persists saga state around durable message dispatch.
/// </summary>
public sealed class SagaProcessorHook : IProcessorEnvelopeHook
{
    private const int MaxCompletionAttempts = 3;

    private static readonly ConcurrentDictionary<Type, SerializeStateInvoker> SerializeInvokers = new();

    private static readonly Action<ILogger, string, Guid, string, Exception?> ContinuerSkippedMessage =
        LoggerMessage.Define<string, Guid, string>(
            LogLevel.Debug,
            new EventId(2001, nameof(ContinuerSkipped)),
            "Skipping {ContractName} message {MessageId} for saga definition '{SagaDefinitionId}': no saga instance exists for the message business key.");

    private static readonly Action<ILogger, string, Guid, Exception?> BlankBusinessKeyMessage =
        LoggerMessage.Define<string, Guid>(
            LogLevel.Warning,
            new EventId(2002, nameof(BlankBusinessKey)),
            "Skipping {ContractName} message {MessageId}: the registered business-key selector returned a blank key, so no saga instance can be identified and the handler does not run without a saga scope.");

    private readonly object _correlationGateSync = new();

    private readonly Dictionary<string, CorrelationGate> _correlationGates = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<Guid, (string Key, CorrelationGate Gate)> _dispatchGates = new();

    private readonly ConcurrentDictionary<Guid, byte> _suppressedDispatches = new();

    private readonly ConcurrentDictionary<Guid, Activity?> _sagaActivities = new();

    private readonly SagaExecutionContext _context;

    private readonly ISagaStore _sagaStore;

    private readonly IMessageSerializer _serializer;

    private readonly ISagaStateTypeRegistry _stateTypeRegistry;

    private readonly ISagaCorrelationResolver _correlationResolver;

    private readonly IContractReader _contractReader;

    private readonly ILogger<SagaProcessorHook>? _logger;

    /// <summary>
    ///     Creates a processor hook that loads and persists saga state around durable message dispatch.
    /// </summary>
    /// <param name="sagaStore">The durable saga store.</param>
    /// <param name="stateTypeRegistry">The registry that maps saga definition identifiers to state types.</param>
    /// <param name="correlationResolver">The resolver that maps message business keys to saga correlations.</param>
    /// <param name="serializer">The serializer used to snapshot saga state for change detection.</param>
    /// <param name="context">The ambient saga context exposed to handlers.</param>
    /// <param name="contractReader">The contract reader used to resolve message types for business-key correlation.</param>
    /// <param name="logger">
    ///     Logger for skipped continuer and blank business-key diagnostics, or <see langword="null" /> for no logging.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="sagaStore" />, <paramref name="stateTypeRegistry" />, <paramref name="correlationResolver" />,
    ///     <paramref name="serializer" />, <paramref name="context" />, or <paramref name="contractReader" /> is
    ///     <see langword="null" />.
    /// </exception>
    public SagaProcessorHook(
        ISagaStore sagaStore,
        ISagaStateTypeRegistry stateTypeRegistry,
        ISagaCorrelationResolver correlationResolver,
        IMessageSerializer serializer,
        SagaExecutionContext context,
        IContractReader contractReader,
        ILogger<SagaProcessorHook>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sagaStore);
        ArgumentNullException.ThrowIfNull(stateTypeRegistry);
        ArgumentNullException.ThrowIfNull(correlationResolver);
        ArgumentNullException.ThrowIfNull(serializer);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(contractReader);
        _sagaStore = sagaStore;
        _stateTypeRegistry = stateTypeRegistry;
        _correlationResolver = correlationResolver;
        _serializer = serializer;
        _context = context;
        _contractReader = contractReader;
        _logger = logger;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     A contract with a business-key registration resolves its saga correlation from the message body, so the
    ///     envelope correlation keeps carrying trace correlation only. A contract with no registration keeps the
    ///     envelope correlation behavior. Business-key resolution deserializes the envelope payload once for the
    ///     selector; the axis dispatcher deserializes it again for handler execution.
    /// </remarks>
    public async Task BeforeDispatchAsync(IProcessorEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        _context.Reset();

        if (TryFindBusinessKeyMessageType(envelope, out var businessKeyMessageType))
        {
            if (envelope.Payload is null)
            {
                throw new InvalidOperationException(
                    $"Saga contract '{envelope.ContractName}' has a business-key registration but the envelope carries no payload, so its business key cannot be resolved.");
            }

            var resolution = await ResolveBusinessKeyAsync(envelope, businessKeyMessageType, cancellationToken)
                .ConfigureAwait(false);

            if (resolution is null)
            {
                _suppressedDispatches[envelope.MessageId] = 0;
                BlankBusinessKey(_logger, envelope.ContractName, envelope.MessageId);
                _context.Reset();
                return;
            }

            await BeginScopeAsync(envelope, resolution.Correlation, resolution.CanStart, cancellationToken)
                .ConfigureAwait(false);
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

        var correlation = CreateCorrelation(envelope, sagaDefinitionId);

        await BeginScopeAsync(envelope, correlation, canStart: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task BeginScopeAsync(
        IProcessorEnvelope envelope,
        SagaCorrelation correlation,
        bool canStart,
        CancellationToken cancellationToken)
    {
        var stateType = _stateTypeRegistry.ResolveStateType(correlation.SagaDefinitionId);

        if (stateType is null)
        {
            return;
        }

        var correlationKey = CreateCorrelationKey(correlation);
        var correlationGate = AcquireCorrelationGate(correlationKey);

        try
        {
            await correlationGate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            _dispatchGates[envelope.MessageId] = (correlationKey, correlationGate);
        }
        catch
        {
            ReleaseCorrelationGate(correlationKey, correlationGate);
            throw;
        }

        try
        {
            var initialState = Activator.CreateInstance(stateType)
                ?? throw new InvalidOperationException($"Could not create saga state type '{stateType.FullName}'.");
            var initialSnapshot = await SerializeStateAsync(stateType, initialState, cancellationToken).ConfigureAwait(false);
            _context.Begin(envelope.MessageId, correlation, initialState, 0, initialSnapshot);
        }
        catch
        {
            ReleaseDispatchGate(envelope.MessageId);
            throw;
        }

        try
        {
            var loaded = await SagaStoreInvoker.LoadAsync(_sagaStore, stateType, correlation, cancellationToken)
                .ConfigureAwait(false);

            if (loaded?.LastAppliedMessageId == envelope.MessageId)
            {
                _suppressedDispatches[envelope.MessageId] = 0;
                _context.Reset();
                ReleaseDispatchGate(envelope.MessageId);
                return;
            }

            if (loaded?.IsCompleted == true || loaded?.Status == SagaStatus.Faulted)
            {
                _context.Reset();
                ReleaseDispatchGate(envelope.MessageId);
                return;
            }

            if (loaded is not null)
            {
                var loadedSnapshot = await SerializeStateAsync(stateType, loaded.Value.State, cancellationToken).ConfigureAwait(false);
                _context.RefreshLoadedState(
                    loaded.Value.State,
                    loaded.Value.Version,
                    loadedSnapshot,
                    loaded.Value.Status,
                    loaded.Value.StatusReason);
                return;
            }

            if (!canStart)
            {
                _suppressedDispatches[envelope.MessageId] = 0;
                ContinuerSkipped(_logger, envelope.ContractName, envelope.MessageId, correlation.SagaDefinitionId);
                _context.Reset();
                ReleaseDispatchGate(envelope.MessageId);
                return;
            }
        }
        catch
        {
            _context.Reset();
            ReleaseDispatchGate(envelope.MessageId);
            throw;
        }

        if (!IsOrchestrationStateType(stateType))
        {
            SagaTelemetry.RecordStarted(correlation.SagaDefinitionId, correlation.CorrelationId);
        }
        _sagaActivities[envelope.MessageId] = SagaTelemetry.StartSagaActivity(
            correlation.SagaDefinitionId,
            correlation.CorrelationId);
    }

    private bool TryFindBusinessKeyMessageType(
        IProcessorEnvelope envelope,
        [NotNullWhen(true)] out Type? messageType)
    {
        messageType = null;

        var resolved = _contractReader.TryGetMessageType(envelope.ContractName, envelope.ContractVersion);

        if (resolved is null || !_correlationResolver.HasRegistration(resolved))
        {
            return false;
        }

        messageType = resolved;
        return true;
    }

    /// <summary>
    ///     Resolves the saga correlation for one envelope from its message business key.
    /// </summary>
    /// <param name="envelope">The processor envelope.</param>
    /// <param name="messageType">The registered CLR message type resolved from the envelope contract.</param>
    /// <param name="cancellationToken">Cancels business-key resolution before completion.</param>
    /// <returns>
    ///     The business-key resolution, or <see langword="null" /> when the selector returned a blank key. The caller
    ///     then logs a warning and suppresses the dispatch, so the handler never runs without a saga scope. The
    ///     envelope correlation is not a fallback here: it applies only to a contract with no business-key registration.
    /// </returns>
    /// <remarks>
    ///     A selector that throws surfaces its exception to the processor retry policy like any other
    ///     before-dispatch failure, because silently substituting the envelope correlation would split one
    ///     business workflow across two saga rows.
    /// </remarks>
    private async Task<SagaCorrelationResolution?> ResolveBusinessKeyAsync(
        IProcessorEnvelope envelope,
        Type messageType,
        CancellationToken cancellationToken)
    {
        var message = await _serializer.DeserializeAsync(messageType, envelope.Payload!, cancellationToken)
            .ConfigureAwait(false);

        return _correlationResolver.TryResolve(message, envelope.TenantId, out var resolution) ? resolution : null;
    }

    private static void ContinuerSkipped(
        ILogger<SagaProcessorHook>? logger,
        string contractName,
        Guid messageId,
        string sagaDefinitionId)
    {
        if (logger is null)
        {
            return;
        }

        ContinuerSkippedMessage(logger, contractName, messageId, sagaDefinitionId, null);
    }

    private static void BlankBusinessKey(
        ILogger<SagaProcessorHook>? logger,
        string contractName,
        Guid messageId)
    {
        if (logger is null)
        {
            return;
        }

        BlankBusinessKeyMessage(logger, contractName, messageId, null);
    }

    /// <summary>
    ///     Determines whether a state type is an orchestrator-owned orchestration state, whose runner records the
    ///     started counter itself.
    /// </summary>
    /// <param name="stateType">The saga state type resolved for the correlation.</param>
    /// <returns><see langword="true" /> when the runner owns started-counter recording for this state type.</returns>
    /// <remarks>
    ///     The hook and the runner both see a missing orchestration row for a new orchestrated saga, because the
    ///     hook persists only after dispatch. Recording in both places would count one start twice, so the hook
    ///     records starts only for classic saga state types.
    /// </remarks>
    private static bool IsOrchestrationStateType(Type stateType)
    {
        return stateType.IsGenericType &&
            stateType.GetGenericTypeDefinition() == typeof(SagaOrchestration<>);
    }

    /// <inheritdoc />
    public void PrepareDispatchScope(IProcessorEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        TryAttachScope(envelope);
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

        try
        {
            _suppressedDispatches.TryRemove(envelope.MessageId, out _);

            if (_context.TryAttach(envelope.MessageId))
            {
                _context.Reset();
            }
        }
        finally
        {
            StopSagaActivity(envelope.MessageId);
            ReleaseDispatchGate(envelope.MessageId);
        }
    }

    /// <inheritdoc />
    public async Task AfterDispatchAsync(IProcessorEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        TryAttachScope(envelope);

        if (!_context.IsActive || _context.Correlation is null)
        {
            _context.Reset();
            return;
        }

        try
        {
            await PersistActiveScopeAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _context.Reset();
            StopSagaActivity(envelope.MessageId);
            ReleaseDispatchGate(envelope.MessageId);
        }
    }

    private void StopSagaActivity(Guid messageId)
    {
        if (_sagaActivities.TryRemove(messageId, out var activity))
        {
            activity?.Dispose();
        }
    }

    private async Task PersistActiveScopeAsync(CancellationToken cancellationToken)
    {
        if (_context.Correlation is null)
        {
            return;
        }

        var state = _context.GetActiveState();
        string? currentStateJson = null;

        if (!_context.IsDirty && _context.StateObserved)
        {
            currentStateJson = await SerializeStateAsync(state.GetType(), state, cancellationToken).ConfigureAwait(false);
        }

        var hasChanges = _context.HasChanges(currentStateJson);

        if (hasChanges && _context.ShouldComplete)
        {
            await SagaStoreInvoker.SaveAndCompleteAsync(
                    _sagaStore,
                    state.GetType(),
                    _context.Correlation,
                    state,
                    _context.Version,
                    _context.DispatchId,
                    _context.StatusReason,
                    cancellationToken)
                .ConfigureAwait(false);

            SagaTelemetry.RecordCompleted(_context.Correlation.SagaDefinitionId, _context.Correlation.CorrelationId);

            return;
        }

        if (hasChanges)
        {
            await SagaStoreInvoker.SaveAsync(
                    _sagaStore,
                    state.GetType(),
                    _context.Correlation,
                    state,
                    _context.Version,
                    _context.DispatchId,
                    cancellationToken,
                    _context.Status,
                    _context.StatusReason)
                .ConfigureAwait(false);

            return;
        }

        if (_context.ShouldComplete)
        {
            await PersistCompletionAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Persists completion intent, reloading only when a concurrent writer advanced the saga version.
    /// </summary>
    /// <param name="cancellationToken">Cancels completion persistence before completion.</param>
    /// <returns>A task that completes when the saga is completed or already completed.</returns>
    /// <remarks>
    ///     Completion is idempotent and can be retried against a newer version. Dirty state is never retried here because
    ///     the hook cannot safely merge an arbitrary handler-owned state snapshot with a concurrent update. When
    ///     <c>Complete()</c> is the first saga interaction, no row exists at version 0; the hook saves the initial
    ///     snapshot and completes the new row instead of reporting a concurrency conflict.
    /// </remarks>
    private async Task PersistCompletionAsync(CancellationToken cancellationToken)
    {
        if (_context.Correlation is null)
        {
            return;
        }

        var correlation = _context.Correlation;
        var stateType = _stateTypeRegistry.ResolveStateType(correlation.SagaDefinitionId);

        if (stateType is null)
        {
            throw new InvalidOperationException(
                $"Saga definition '{correlation.SagaDefinitionId}' is not registered.");
        }

        for (var attempt = 0; attempt < MaxCompletionAttempts; attempt++)
        {
            try
            {
                await _sagaStore.CompleteAsync(
                        SagaCompleteItem.From(correlation, _context.Version, _context.DispatchId),
                        cancellationToken)
                    .ConfigureAwait(false);
                SagaTelemetry.RecordCompleted(correlation.SagaDefinitionId, correlation.CorrelationId);
                return;
            }
            catch (SagaConcurrencyException) when (attempt < MaxCompletionAttempts - 1)
            {
                var loaded = await SagaStoreInvoker.LoadAsync(_sagaStore, stateType, correlation, cancellationToken)
                    .ConfigureAwait(false);

                if (loaded?.IsCompleted == true || loaded?.Status == SagaStatus.Faulted)
                {
                    return;
                }

                if (loaded is null)
                {
                    if (_context.Version == 0)
                    {
                        var state = _context.GetActiveState();
                        await SagaStoreInvoker.SaveAsync(
                                _sagaStore,
                                stateType,
                                correlation,
                                state,
                                0,
                                _context.DispatchId,
                                cancellationToken,
                                _context.Status,
                                _context.StatusReason)
                            .ConfigureAwait(false);
                        var savedSnapshot = await SerializeStateAsync(stateType, state, cancellationToken).ConfigureAwait(false);
                        _context.RefreshLoadedState(state, 1, savedSnapshot, _context.Status, _context.StatusReason);
                        continue;
                    }

                    throw new SagaConcurrencyException(correlation);
                }

                var loadedSnapshot = await SerializeStateAsync(stateType, loaded.Value.State, cancellationToken).ConfigureAwait(false);
                _context.RefreshLoadedState(
                    loaded.Value.State,
                    loaded.Value.Version,
                    loadedSnapshot,
                    loaded.Value.Status,
                    loaded.Value.StatusReason);
            }
        }
    }

    /// <summary>
    ///     Serializes one saga state object with the saga serializer.
    /// </summary>
    /// <param name="stateType">The saga state type that closes the generic serializer call.</param>
    /// <param name="state">The state object.</param>
    /// <param name="cancellationToken">Cancels serialization before completion.</param>
    /// <returns>The serialized state JSON.</returns>
    /// <remarks>
    ///     The generic call is closed over the runtime state type so serializers that depend on the compile-time
    ///     type argument observe the state type rather than <see cref="object" />.
    /// </remarks>
    private async Task<string> SerializeStateAsync(Type stateType, object state, CancellationToken cancellationToken)
    {
        var invoker = SerializeInvokers.GetOrAdd(stateType, CreateSerializeInvoker);
        return await invoker(_serializer, state, cancellationToken).ConfigureAwait(false);
    }

    private static SerializeStateInvoker CreateSerializeInvoker(Type stateType)
    {
        var method = typeof(IMessageSerializer)
            .GetMethod(nameof(IMessageSerializer.SerializeAsync), BindingFlags.Public | BindingFlags.Instance)!
            .MakeGenericMethod(stateType);

        return (serializer, state, cancellationToken) =>
            (Task<string>) method.Invoke(serializer, [state, cancellationToken])!;
    }

    private static SagaCorrelation CreateCorrelation(IProcessorEnvelope envelope, string sagaDefinitionId)
    {
        return new SagaCorrelation
        {
            CorrelationId = envelope.CorrelationId!,
            SagaDefinitionId = sagaDefinitionId,
            TenantId = envelope.TenantId
        };
    }

    private void TryAttachScope(IProcessorEnvelope envelope)
    {
        _context.TryAttach(envelope.MessageId);
    }

    private static string CreateCorrelationKey(SagaCorrelation correlation)
    {
        return $"{correlation.TenantId}\u001f{correlation.SagaDefinitionId}\u001f{correlation.CorrelationId}";
    }

    private CorrelationGate AcquireCorrelationGate(string key)
    {
        lock (_correlationGateSync)
        {
            if (!_correlationGates.TryGetValue(key, out var gate))
            {
                gate = new CorrelationGate();
                _correlationGates[key] = gate;
            }

            gate.WaiterCount++;
            return gate;
        }
    }

    private void ReleaseDispatchGate(Guid messageId)
    {
        if (_dispatchGates.TryRemove(messageId, out var registration))
        {
            registration.Gate.Semaphore.Release();
            ReleaseCorrelationGate(registration.Key, registration.Gate);
        }
    }

    private void ReleaseCorrelationGate(string key, CorrelationGate gate)
    {
        lock (_correlationGateSync)
        {
            gate.WaiterCount--;
            if (gate.WaiterCount == 0 && _correlationGates.Remove(key))
            {
                gate.Semaphore.Dispose();
            }
        }
    }

    /// <summary>
    ///     Delegate that serializes saga state for one runtime-resolved state type.
    /// </summary>
    /// <param name="serializer">The message serializer.</param>
    /// <param name="state">The state object.</param>
    /// <param name="cancellationToken">Cancels serialization before completion.</param>
    /// <returns>The serialized state JSON.</returns>
    private delegate Task<string> SerializeStateInvoker(
        IMessageSerializer serializer,
        object state,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Tracks one correlation semaphore and its active waiters.
    /// </summary>
    private sealed class CorrelationGate
    {
        /// <summary>
        ///     Semaphore that serializes one saga correlation.
        /// </summary>
        internal SemaphoreSlim Semaphore { get; } = new(1, 1);

        /// <summary>
        ///     Number of active owners and waiters.
        /// </summary>
        internal int WaiterCount { get; set; }

    }
}
