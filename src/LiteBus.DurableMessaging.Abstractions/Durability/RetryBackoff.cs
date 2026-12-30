namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Selects how the delay before a retry grows between attempts in inbox and outbox processors.
/// </summary>
/// <remarks>
///     The strategy controls delay growth only. The maximum delay, jitter, and schedule ladder come from
///     <see cref="RetryOptions" />.
/// </remarks>
public enum RetryBackoff
{
    /// <summary>
    ///     Each retry uses the same delay before jitter is applied.
    /// </summary>
    Fixed = 0,

    /// <summary>
    ///     Each retry increases the delay exponentially before the maximum delay cap and jitter are applied.
    /// </summary>
    Exponential = 1,

    /// <summary>
    ///     Each retry takes its delay from the explicit ladder in <see cref="RetryOptions.Delays" />.
    /// </summary>
    Schedule = 2
}
