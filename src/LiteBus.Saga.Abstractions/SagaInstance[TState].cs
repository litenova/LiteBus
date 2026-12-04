namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Represents one loaded saga instance and its optimistic concurrency token.
/// </summary>
/// <typeparam name="TState">The saga state type.</typeparam>
public sealed class SagaInstance<TState>
    where TState : class, new()
{
    /// <summary>
    ///     Gets the correlation that identifies this saga instance.
    /// </summary>
    public required SagaCorrelation Correlation { get; init; }

    /// <summary>
    ///     Gets the current saga state deserialized from storage.
    /// </summary>
    public required TState State { get; init; }

    /// <summary>
    ///     Gets the optimistic lock version used on the next save attempt.
    /// </summary>
    public required int Version { get; init; }

    /// <summary>
    ///     Gets the lifecycle state stored for the saga instance.
    /// </summary>
    public required SagaStatus Status { get; init; }

    /// <summary>
    ///     Gets the optional reason stored alongside a non-running lifecycle state, for example why a saga is held.
    /// </summary>
    public string? StatusReason { get; init; }

    /// <summary>
    ///     Gets a value indicating whether the saga has already been completed in storage.
    /// </summary>
    public bool IsCompleted => Status == SagaStatus.Completed;

    /// <summary>
    ///     Gets the durable inbox message identifier most recently applied to this saga row.
    /// </summary>
    public Guid? LastAppliedMessageId { get; init; }
}
