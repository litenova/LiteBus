using System.Collections.Concurrent;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga;

/// <summary>
///     Ambient saga scope used by the inbox processor hook during one envelope dispatch.
/// </summary>
/// <remarks>
///     Scope state is keyed by durable message identifier so parallel dispatches for the same saga correlation retain
///     independent state snapshots. An instance <see cref="AsyncLocal{T}" /> identifies the scope attached to the current
///     asynchronous execution flow.
/// </remarks>
public sealed class SagaExecutionContext : ISagaContext
{
    /// <summary>
    ///     The active dispatch scopes keyed by durable message identifier.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, Scope> _scopes = new();

    /// <summary>
    ///     The durable message identifier for the active scope on the current asynchronous execution flow.
    /// </summary>
    private readonly AsyncLocal<Guid?> _ambientDispatchId = new();

    /// <summary>
    ///     Gets a value indicating whether the saga should be marked completed after dispatch.
    /// </summary>
    internal bool ShouldComplete => GetActiveScope()?.ShouldComplete ?? false;

    /// <summary>
    ///     Gets a value indicating whether <see cref="SetState" /> replaced state during dispatch.
    /// </summary>
    internal bool IsDirty => GetActiveScope()?.IsDirty ?? false;

    /// <summary>
    ///     Gets a value indicating whether state was observed during dispatch.
    /// </summary>
    internal bool StateObserved => GetActiveScope()?.StateObserved ?? false;

    /// <summary>
    ///     Gets the optimistic lock version observed when the saga was loaded.
    /// </summary>
    internal int Version => GetActiveScope()?.Version ?? 0;

    /// <summary>
    ///     Gets the lifecycle state that the active scope will persist on the next store write.
    /// </summary>
    internal SagaStatus Status => GetActiveScope()?.Status ?? SagaStatus.Running;

    /// <summary>
    ///     Gets the status reason that the active scope will persist on the next store write.
    /// </summary>
    internal string? StatusReason => GetActiveScope()?.StatusReason;

    /// <summary>
    ///     Gets the durable message identifier for the active dispatch.
    /// </summary>
    internal Guid? DispatchId => _ambientDispatchId.Value;

    /// <inheritdoc />
    public bool IsActive => GetActiveScope() is not null;

    /// <inheritdoc />
    public SagaCorrelation? Correlation => GetActiveScope()?.Correlation;

    /// <inheritdoc />
    public TState GetState<TState>()
        where TState : class, new()
    {
        var scope = GetRequiredActiveScope();
        EnsureStateType(scope, typeof(TState));
        scope.StateObserved = true;
        return (TState) scope.State;
    }

    /// <inheritdoc />
    public void SetState<TState>(TState state)
        where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(state);

        var scope = GetRequiredActiveScope();
        EnsureStateType(scope, typeof(TState));
        scope.State = state;
        scope.IsDirty = true;
    }

    /// <inheritdoc />
    public void Complete()
    {
        GetRequiredActiveScope().ShouldComplete = true;
    }

    /// <inheritdoc />
    public void SetStatus(SagaStatus status, string? reason = null)
    {
        var scope = GetRequiredActiveScope();
        scope.Status = status;
        scope.StatusReason = reason;
    }

    /// <summary>
    ///     Begins a saga scope for one durable message and state snapshot.
    /// </summary>
    /// <param name="dispatchId">The unique durable message identifier for the dispatch.</param>
    /// <param name="correlation">The saga correlation.</param>
    /// <param name="state">The current state object.</param>
    /// <param name="version">The optimistic lock version.</param>
    /// <param name="stateSnapshotJson">The state serialized when the scope was attached, used for change detection.</param>
    /// <param name="status">The lifecycle state loaded from storage.</param>
    /// <param name="statusReason">The status reason loaded from storage.</param>
    internal void Begin(
        Guid dispatchId,
        SagaCorrelation correlation,
        object state,
        int version,
        string stateSnapshotJson,
        SagaStatus status = SagaStatus.Running,
        string? statusReason = null)
    {
        if (dispatchId == Guid.Empty)
        {
            throw new ArgumentException("A saga dispatch identifier cannot be empty.", nameof(dispatchId));
        }

        ArgumentNullException.ThrowIfNull(correlation);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(stateSnapshotJson);
        ArgumentOutOfRangeException.ThrowIfNegative(version);

        if (!_scopes.TryAdd(
            dispatchId,
            new Scope(correlation, state, state.GetType(), version, stateSnapshotJson, status, statusReason)))
        {
            throw new InvalidOperationException($"A saga scope is already active for dispatch '{dispatchId}'.");
        }

        _ambientDispatchId.Value = dispatchId;
    }

    /// <summary>
    ///     Re-attaches a previously started dispatch scope for one durable message on the current asynchronous flow.
    /// </summary>
    /// <param name="dispatchId">The unique durable message identifier for the dispatch.</param>
    /// <returns>
    ///     <see langword="true" /> when a scope exists for the message; otherwise, <see langword="false" />.
    ///     An empty identifier has no scope and returns <see langword="false" /> without throwing, so abandon paths
    ///     that cannot validate the envelope still release their other state.
    /// </returns>
    internal bool TryAttach(Guid dispatchId)
    {
        if (dispatchId == Guid.Empty)
        {
            _ambientDispatchId.Value = null;
            return false;
        }

        if (!_scopes.TryGetValue(dispatchId, out _))
        {
            _ambientDispatchId.Value = null;
            return false;
        }

        _ambientDispatchId.Value = dispatchId;
        return true;
    }

    /// <summary>
    ///     Replaces the loaded state snapshot and version without clearing handler mutations.
    /// </summary>
    /// <param name="state">The state object loaded from the store.</param>
    /// <param name="version">The optimistic lock version loaded from the store.</param>
    /// <param name="stateSnapshotJson">The loaded state serialized for change detection.</param>
    /// <param name="status">The lifecycle state loaded from storage.</param>
    /// <param name="statusReason">The status reason loaded from storage.</param>
    internal void RefreshLoadedState(
        object state,
        int version,
        string stateSnapshotJson,
        SagaStatus status = SagaStatus.Running,
        string? statusReason = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(stateSnapshotJson);
        ArgumentOutOfRangeException.ThrowIfNegative(version);

        var scope = GetRequiredActiveScope();
        EnsureStateType(scope, state.GetType());
        scope.State = state;
        scope.Version = version;
        scope.StateSnapshotJson = stateSnapshotJson;
        scope.Status = status;
        scope.StatusReason = statusReason;
    }

    /// <summary>
    ///     Clears the active saga scope for the current asynchronous execution flow.
    /// </summary>
    /// <remarks>
    ///     An empty ambient identifier clears the ambient value without touching the scope dictionary, because
    ///     <see cref="Begin" /> never admits an empty identifier and no keyed scope can exist for one.
    /// </remarks>
    internal void Reset()
    {
        var dispatchId = _ambientDispatchId.Value;

        _ambientDispatchId.Value = null;

        if (dispatchId.HasValue && dispatchId.Value != Guid.Empty)
        {
            _scopes.TryRemove(dispatchId.Value, out _);
        }
    }

    /// <summary>
    ///     Determines whether the active scope holds state changes relative to its load snapshot.
    /// </summary>
    /// <param name="currentStateJson">
    ///     The current state serialized with the saga serializer, or <see langword="null" /> when state was never
    ///     observed during dispatch.
    /// </param>
    /// <returns>
    ///     <see langword="true" /> when <see cref="SetState" /> was called or the serialized state differs
    ///     from the snapshot; otherwise, <see langword="false" />.
    /// </returns>
    internal bool HasChanges(string? currentStateJson)
    {
        return GetActiveScope()?.HasChanges(currentStateJson) ?? false;
    }

    /// <summary>
    ///     Gets the active state object without a generic constraint.
    /// </summary>
    /// <returns>The active state object.</returns>
    internal object GetActiveState()
    {
        return GetRequiredActiveScope().State;
    }

    /// <summary>
    ///     Gets the active scope for the current asynchronous execution flow.
    /// </summary>
    /// <returns>The active scope when one is attached; otherwise, <see langword="null" />.</returns>
    private Scope? GetActiveScope()
    {
        if (_ambientDispatchId.Value is { } dispatchId && _scopes.TryGetValue(dispatchId, out var attachedScope))
        {
            return attachedScope;
        }

        return null;
    }

    /// <summary>
    ///     Gets the active scope or throws when the current execution flow has not attached one.
    /// </summary>
    /// <returns>The active dispatch scope.</returns>
    private Scope GetRequiredActiveScope()
    {
        return GetActiveScope()
            ?? throw new InvalidOperationException("No saga scope is active for the current dispatch.");
    }

    /// <summary>
    ///     Verifies that a saga operation uses the state type registered for the active definition.
    /// </summary>
    /// <param name="scope">The active saga scope.</param>
    /// <param name="stateType">The state type requested by the operation.</param>
    private static void EnsureStateType(Scope scope, Type stateType)
    {
        if (scope.StateType != stateType)
        {
            throw new InvalidOperationException(
                $"Saga state type '{stateType.FullName}' does not match the registered type '{scope.StateType.FullName}'.");
        }
    }

    /// <summary>
    ///     One dispatch-scoped saga state bag.
    /// </summary>
    private sealed class Scope
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="Scope" /> class.
        /// </summary>
        /// <param name="correlation">The saga correlation.</param>
        /// <param name="state">The current state object.</param>
        /// <param name="stateType">The registered state type.</param>
        /// <param name="version">The optimistic lock version.</param>
        /// <param name="stateSnapshotJson">The state serialized when the scope was attached.</param>
        /// <param name="status">The lifecycle state loaded from storage.</param>
        /// <param name="statusReason">The status reason loaded from storage.</param>
        internal Scope(
            SagaCorrelation correlation,
            object state,
            Type stateType,
            int version,
            string stateSnapshotJson,
            SagaStatus status,
            string? statusReason)
        {
            Correlation = correlation;
            State = state;
            StateType = stateType;
            Version = version;
            StateSnapshotJson = stateSnapshotJson;
            Status = status;
            StatusReason = statusReason;
        }

        /// <summary>
        ///     Gets the active correlation for this scope.
        /// </summary>
        internal SagaCorrelation Correlation { get; }

        /// <summary>
        ///     Gets or sets the active state object for this scope.
        /// </summary>
        internal object State { get; set; }

        /// <summary>
        ///     Gets the registered saga state type that all replacements must preserve.
        /// </summary>
        internal Type StateType { get; }

        /// <summary>
        ///     Gets or sets the optimistic lock version observed when the saga was loaded.
        /// </summary>
        internal int Version { get; set; }

        /// <summary>
        ///     Gets or sets the lifecycle state the scope will persist on the next store write.
        /// </summary>
        internal SagaStatus Status { get; set; }

        /// <summary>
        ///     Gets or sets the status reason the scope will persist on the next store write.
        /// </summary>
        internal string? StatusReason { get; set; }

        /// <summary>
        ///     Gets or sets the state serialized when the scope was attached, used for change detection.
        /// </summary>
        internal string StateSnapshotJson { get; set; }

        /// <summary>
        ///     Gets or sets a value indicating whether the saga should be marked completed after dispatch.
        /// </summary>
        internal bool ShouldComplete { get; set; }

        /// <summary>
        ///     Gets or sets a value indicating whether <see cref="SagaExecutionContext.SetState" /> replaced
        ///     state during dispatch.
        /// </summary>
        internal bool IsDirty { get; set; }

        /// <summary>
        ///     Gets or sets a value indicating whether state was observed during dispatch.
        /// </summary>
        internal bool StateObserved { get; set; }

        /// <summary>
        ///     Determines whether this scope holds state changes relative to its load snapshot.
        /// </summary>
        /// <param name="currentStateJson">
        ///     The current state serialized with the saga serializer, or <see langword="null" /> when state was
        ///     never observed during dispatch.
        /// </param>
        /// <returns>
        ///     <see langword="true" /> when <see cref="SagaExecutionContext.SetState" /> was called or the
        ///     serialized state differs from the snapshot; otherwise, <see langword="false" />.
        /// </returns>
        internal bool HasChanges(string? currentStateJson)
        {
            return IsDirty
                || (currentStateJson is not null
                    && !string.Equals(currentStateJson, StateSnapshotJson, StringComparison.Ordinal));
        }
    }
}
