using System;
using System.Collections.Concurrent;
using System.Linq;

namespace LiteBus.Transport;

/// <summary>
///     Creates and returns independent publisher circuit breakers keyed by destination.
/// </summary>
public sealed class TransportCircuitBreakerRegistry : ITransportCircuitBreakerRegistry
{
    private readonly TransportCircuitBreakerOptions _options;

    private readonly ConcurrentDictionary<string, ITransportCircuitBreaker> _publisherCircuits =
        new(StringComparer.Ordinal);

    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Creates a circuit breaker registry from optional settings and a time source.
    /// </summary>
    /// <param name="options">
    ///     Settings applied to each publisher circuit. When <see langword="null" />, default settings apply.
    /// </param>
    /// <param name="timeProvider">
    ///     Monotonic time source used to measure break durations. When <see langword="null" />,
    ///     <see cref="TimeProvider.System" /> applies.
    /// </param>
    public TransportCircuitBreakerRegistry(
        TransportCircuitBreakerOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        _options = options ?? new TransportCircuitBreakerOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public bool IsAnyOpen => _publisherCircuits.Values.Any(circuitBreaker => circuitBreaker.IsOpen);

    /// <inheritdoc />
    public long FailureCount => _publisherCircuits.Values.Sum(circuitBreaker => (long) circuitBreaker.FailureCount);

    /// <inheritdoc />
    public ITransportCircuitBreaker GetPublisherCircuit(string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        return _publisherCircuits.GetOrAdd(
            destination,
            _ => new TransportCircuitBreaker(_options, _timeProvider));
    }
}
