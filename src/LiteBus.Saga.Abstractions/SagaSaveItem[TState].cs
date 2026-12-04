namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Describes one saga state save with optimistic concurrency expectations.
/// </summary>
/// <typeparam name="TState">The saga state type being persisted.</typeparam>
/// <param name="Correlation">The correlation that identifies the saga instance.</param>
/// <param name="State">The state snapshot to persist.</param>
/// <param name="ExpectedVersion">
///     The version observed on the last load. Use <c>0</c> when inserting a new saga row.
/// </param>
public sealed record SagaSaveItem<TState>(SagaCorrelation Correlation, TState State, int ExpectedVersion)
    where TState : class, new()
{
    /// <summary>
    ///     Gets the lifecycle state persisted with the saga row.
    /// </summary>
    public SagaStatus Status { get; init; } = SagaStatus.Running;

    /// <summary>
    ///     Gets the optional reason persisted alongside a non-running lifecycle state, for example why a saga is held.
    /// </summary>
    public string? StatusReason { get; init; }

    /// <summary>
    ///     Gets the durable inbox message identifier applied by this save, when available.
    /// <remarks>
    ///     A save without an identifier preserves the stored marker instead of clearing it. The marker suppresses
    ///     redelivery of only the most recently applied message; an older message redelivered after a newer message
    ///     advanced the row runs its handler again. Handlers with external side effects must add their own idempotency.
    /// </remarks>
    /// </summary>
    public Guid? AppliedMessageId { get; init; }
    /// <summary>
    ///     Creates a save item from the active correlation, state snapshot, and expected version.
    /// </summary>
    /// <param name="correlation">The saga correlation.</param>
    /// <param name="state">The state snapshot to persist.</param>
    /// <param name="expectedVersion">The optimistic lock version observed on load.</param>
    /// <param name="appliedMessageId">The durable inbox message identifier applied by this save.</param>
    /// <returns>The save item passed to <see cref="ISagaStore.SaveAsync{TState}" />.</returns>
    public static SagaSaveItem<TState> From(
        SagaCorrelation correlation,
        TState state,
        int expectedVersion,
        Guid? appliedMessageId = null)
    {
        ArgumentNullException.ThrowIfNull(correlation);
        ArgumentNullException.ThrowIfNull(state);

        return new SagaSaveItem<TState>(correlation, state, expectedVersion)
        {
            AppliedMessageId = appliedMessageId
        };
    }
}
