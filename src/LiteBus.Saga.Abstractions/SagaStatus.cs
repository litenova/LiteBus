namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Names the lifecycle state of one durable saga instance.
/// </summary>
public enum SagaStatus
{
    /// <summary>
    ///     The saga is progressing through its workflow steps.
    /// </summary>
    Running = 0,

    /// <summary>
    ///     The saga is paused until a scheduled wakeup or an external message resumes it.
    /// </summary>
    Waiting = 1,

    /// <summary>
    ///     The saga is held for operator attention or a retry delay, with the cause in
    ///     <see cref="SagaInstance{TState}.StatusReason" />.
    /// </summary>
    Held = 2,

    /// <summary>
    ///     The saga finished its workflow and accepts no further messages.
    /// </summary>
    Completed = 3,

    /// <summary>
    ///     The saga ended with a failure and accepts no further messages.
    /// </summary>
    Faulted = 4,
}
