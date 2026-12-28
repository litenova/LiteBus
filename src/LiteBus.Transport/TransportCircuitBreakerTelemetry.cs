using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace LiteBus.Transport;

/// <summary>
///     OpenTelemetry activity and metric instrumentation for the transport circuit breaker.
/// </summary>
internal static class TransportCircuitBreakerTelemetry
{
    private static readonly Meter Meter = new(LiteBusTransportTelemetry.MeterName);

    private static readonly Counter<long> FailureRecordedCounter =
        Meter.CreateCounter<long>(LiteBusTransportTelemetry.CircuitBreakerFailureRecordedInstrumentName);

    private static readonly Counter<long> OpenedCounter =
        Meter.CreateCounter<long>(LiteBusTransportTelemetry.CircuitBreakerOpenedInstrumentName);

    /// <summary>
    ///     Records that a failure was observed while the circuit remains closed.
    /// </summary>
    /// <param name="failureCount">The consecutive failure count after the increment.</param>
    public static void RecordFailureObserved(int failureCount)
    {
        FailureRecordedCounter.Add(1);

        Activity.Current?.AddEvent(new ActivityEvent(
            LiteBusTransportTelemetry.CircuitBreakerFailureRecordedInstrumentName,
            tags: new ActivityTagsCollection { ["litebus.transport.circuit_breaker.failure_count"] = failureCount }));
    }

    /// <summary>
    ///     Records that the circuit opened after reaching the configured failure threshold.
    /// </summary>
    public static void RecordCircuitOpened()
    {
        OpenedCounter.Add(1);
        Activity.Current?.AddEvent(new ActivityEvent(LiteBusTransportTelemetry.CircuitBreakerOpenedInstrumentName));
    }
}
