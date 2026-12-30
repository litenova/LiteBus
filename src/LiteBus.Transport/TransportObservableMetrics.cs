using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Threading;

namespace LiteBus.Transport;

/// <summary>
///     Registers observable OpenTelemetry gauges for transport circuit breaker state.
/// </summary>
public sealed class TransportObservableMetrics : IDisposable
{
    private readonly Meter _meter;

    private readonly IServiceProvider _serviceProvider;

    private int _disposeState;

    /// <summary>
    ///     Creates transport observable metrics over a service provider.
    /// </summary>
    /// <param name="serviceProvider">Service provider used to resolve the circuit breaker registry and broker identity.</param>
    /// <exception cref="ArgumentNullException"><paramref name="serviceProvider" /> is <see langword="null" />.</exception>
    public TransportObservableMetrics(IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        _serviceProvider = serviceProvider;

        _meter = new Meter(LiteBusTransportTelemetry.MeterName);

        _meter.CreateObservableGauge(
            LiteBusTransportTelemetry.CircuitBreakerOpenInstrumentName,
            ObserveCircuitBreakerOpen,
            description: "Whether any publisher circuit is open where 1 is open and 0 is closed.");

        _meter.CreateObservableGauge(
            LiteBusTransportTelemetry.CircuitBreakerFailureCountInstrumentName,
            ObserveCircuitBreakerFailureCount,
            description: "The sum of current consecutive failures across publisher circuits.");
    }

    /// <summary>
    ///     Disposes the meter and unregisters its observable instruments.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) == 0)
        {
            _meter.Dispose();
        }
    }

    private IEnumerable<Measurement<int>> ObserveCircuitBreakerOpen()
    {
        var registry = ResolveCircuitBreakerRegistry();

        if (registry is null)
        {
            yield break;
        }

        yield return new Measurement<int>(
            registry.IsAnyOpen ? 1 : 0,
            CreateBrokerTags());
    }

    private IEnumerable<Measurement<long>> ObserveCircuitBreakerFailureCount()
    {
        var registry = ResolveCircuitBreakerRegistry();

        if (registry is null)
        {
            yield break;
        }

        yield return new Measurement<long>(
            registry.FailureCount,
            CreateBrokerTags());
    }

    private KeyValuePair<string, object?>[] CreateBrokerTags()
    {
        if (_serviceProvider.GetService(typeof(TransportBrokerIdentity)) is TransportBrokerIdentity identity)
        {
            return
            [
                new KeyValuePair<string, object?>(LiteBusTransportTelemetry.BrokerTagName, identity.Broker)
            ];
        }

        return [];
    }

    private ITransportCircuitBreakerRegistry? ResolveCircuitBreakerRegistry()
    {
        return _serviceProvider.GetService(typeof(ITransportCircuitBreakerRegistry)) as ITransportCircuitBreakerRegistry;
    }
}
