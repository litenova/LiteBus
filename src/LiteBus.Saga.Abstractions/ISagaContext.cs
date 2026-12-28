namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Exposes the active saga state for the envelope currently being dispatched.
/// </summary>
/// <example>
///     Apply a payment to the active saga state:
///     <code>
///         <![CDATA[
///         if (sagaContext.IsActive)
///         {
///             var state = sagaContext.GetState<OrderSagaState>();
///             state.Total += payment.Amount;
///             sagaContext.SetState(state);
///         }
///         ]]>
///     </code>
/// </example>
public interface ISagaContext
{
    /// <summary>
    ///     <see langword="true" /> when a saga scope is active for the current dispatch.
    /// </summary>
    bool IsActive { get; }

    /// <summary>
    ///     Correlation for the active saga scope, or <see langword="null" /> when no scope is active.
    /// </summary>
    SagaCorrelation? Correlation { get; }

    /// <summary>
    ///     Returns the current saga state deserialized for the active correlation.
    /// </summary>
    /// <typeparam name="TState">The saga state type.</typeparam>
    /// <returns>The current state instance.</returns>
    /// <exception cref="InvalidOperationException">
    ///     No saga scope is active, or <typeparamref name="TState" /> does not match the registered state type.
    /// </exception>
    /// <remarks>
    ///     Reading state never marks the scope changed, so reading state and then calling <see cref="Complete" />
    ///     completes the saga. In-place mutations of the returned instance are detected by comparing its serialized
    ///     form against the load snapshot and are persisted without calling <see cref="SetState" />. A state change
    ///     combined with <see cref="Complete" /> in one dispatch is written atomically through
    ///     <see cref="ISagaStore.SaveAndCompleteAsync{TState}" />.
    /// </remarks>
    TState GetState<TState>()
        where TState : class, new();

    /// <summary>
    ///     Replaces the current saga state for the active correlation.
    /// </summary>
    /// <typeparam name="TState">The saga state type.</typeparam>
    /// <param name="state">The updated state snapshot.</param>
    /// <exception cref="ArgumentNullException"><paramref name="state" /> is <see langword="null" />.</exception>
    /// <exception cref="InvalidOperationException">
    ///     No saga scope is active, or <typeparamref name="TState" /> does not match the registered state type.
    /// </exception>
    void SetState<TState>(TState state)
        where TState : class, new();

    /// <summary>
    ///     Marks the active saga completed after dispatch succeeds.
    /// </summary>
    /// <exception cref="InvalidOperationException">No saga scope is active.</exception>
    void Complete();

    /// <summary>
    ///     Records the lifecycle state persisted for the active saga scope.
    /// </summary>
    /// <param name="status">The lifecycle state to persist on the next store write.</param>
    /// <param name="reason">The optional reason stored alongside a non-running lifecycle state.</param>
    /// <exception cref="InvalidOperationException">No saga scope is active.</exception>
    /// <remarks>
    ///     The scope starts with the status loaded from storage. A status change combined with a state change is
    ///     persisted by the same store write; a status change combined with <see cref="Complete" /> completes the
    ///     saga and clears the stored reason, so a reason set during the completing dispatch is not persisted.
    /// </remarks>
    void SetStatus(SagaStatus status, string? reason = null);
}
