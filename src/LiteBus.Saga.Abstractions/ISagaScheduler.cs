namespace LiteBus.Saga.Abstractions;

/// <summary>
///     Schedules saga wakeups through the outbox and cancels them by schedule key.
/// </summary>
/// <remarks>
///     <para>
///         A scheduled wakeup is an ordinary outbox event whose delivery is deferred through outbox visibility and whose
///         schedule key is stamped on the envelope. Scheduling the same key again supersedes the pending wakeup, and
///         cancelling a key removes its pending wakeups, so a superseded or cancelled key never delivers. Delivery of a
///         scheduled wakeup is suppressed when its saga is already completed.
///     </para>
/// </remarks>
public interface ISagaScheduler
{
    /// <summary>
    ///     Enqueues a message for delivery after the supplied delay under the supplied schedule key.
    /// </summary>
    /// <typeparam name="TMessage">The message type enqueued into the outbox.</typeparam>
    /// <param name="message">The message instance to deliver after the delay.</param>
    /// <param name="delay">The non-negative delay before the message becomes visible to the outbox processor.</param>
    /// <param name="key">The stable schedule key; scheduling the same key again supersedes the pending wakeup.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the wakeup is stored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><paramref name="key" /> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delay" /> is negative.</exception>
    Task ScheduleAfterAsync<TMessage>(
        TMessage message,
        TimeSpan delay,
        string key,
        CancellationToken cancellationToken = default)
        where TMessage : notnull;

    /// <summary>
    ///     Removes the pending wakeups stored under the supplied schedule key.
    /// </summary>
    /// <param name="key">The stable schedule key whose pending wakeups never deliver.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the pending wakeups are removed.</returns>
    /// <exception cref="ArgumentException"><paramref name="key" /> is blank.</exception>
    /// <remarks>
    ///     Cancelling an unknown key is a no-op.
    /// </remarks>
    Task CancelScheduledAsync(string key, CancellationToken cancellationToken = default);
}
