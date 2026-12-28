namespace LiteBus.Saga.Abstractions;

/// <summary>
///     One loaded saga instance and its optimistic concurrency token.
/// </summary>
/// <typeparam name="TState">The saga state type.</typeparam>
public sealed class SagaInstance<TState>
    where TState : class, new()
{
    /// <summary>
    ///     Correlation that identifies this saga instance.
    /// </summary>
    public required SagaCorrelation Correlation { get; init; }

    /// <summary>
    ///     Current saga state deserialized from storage.
    /// </summary>
    public required TState State { get; init; }

    /// <summary>
    ///     Optimistic lock version used on the next save attempt.
    /// </summary>
    public required int Version { get; init; }

    /// <summary>
    ///     Lifecycle state stored for the saga instance.
    /// </summary>
    public required SagaStatus Status { get; init; }

    /// <summary>
    ///     Optional reason stored alongside a non-running lifecycle state, for example why a saga is held.
    /// </summary>
    public string? StatusReason { get; init; }

    /// <summary>
    ///     <see langword="true" /> when the saga has already been completed in storage.
    /// </summary>
    public bool IsCompleted => Status == SagaStatus.Completed;

    /// <summary>
    ///     Durable inbox message identifier most recently applied to this saga row.
    /// </summary>
    public Guid? LastAppliedMessageId { get; init; }
}
