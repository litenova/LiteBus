namespace LiteBus.Transport;

/// <summary>
///     Records admission of one operation by a transport circuit breaker.
/// </summary>
/// <remarks>
///     Callers obtain a permit from <see cref="ITransportCircuitBreaker.AcquirePermit" /> and return the same value
///     when recording the operation outcome. The generation stays opaque, so a stale completion cannot mutate a
///     newer open or half-open state.
/// </remarks>
public readonly struct TransportCircuitBreakerPermit
{
    /// <summary>
    ///     Creates a permit for a circuit generation and recovery probe admission.
    /// </summary>
    /// <param name="generation">Circuit generation that admitted the operation.</param>
    /// <param name="isRecoveryProbe">
    ///     <see langword="true" /> when the operation is the single half-open recovery probe.
    /// </param>
    internal TransportCircuitBreakerPermit(long generation, bool isRecoveryProbe)
    {
        Generation = generation;
        IsRecoveryProbe = isRecoveryProbe;
    }

    /// <summary>
    ///     Circuit generation that admitted the operation.
    /// </summary>
    internal long Generation { get; }

    /// <summary>
    ///     Whether the operation is the single half-open recovery probe.
    /// </summary>
    internal bool IsRecoveryProbe { get; }
}
