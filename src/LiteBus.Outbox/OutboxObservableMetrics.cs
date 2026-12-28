using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Outbox.Abstractions;

namespace LiteBus.Outbox;

/// <summary>
///     Registers observable OpenTelemetry gauges for outbox queue depth and processor state.
/// </summary>
internal sealed class OutboxObservableMetrics : IDisposable
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(10);

    private static readonly IReadOnlyDictionary<OutboxStatus, int> EmptyStatusCounts =
        new Dictionary<OutboxStatus, int>();

    private readonly object _cacheLock = new();

    private readonly Meter _meter;

    private readonly IServiceProvider _serviceProvider;

    private int _disposeState;

    private IReadOnlyDictionary<OutboxStatus, int> _cachedCounts = EmptyStatusCounts;

    private DateTimeOffset _cacheExpiresAt;

    private Task _refreshTask = Task.CompletedTask;

    public OutboxObservableMetrics(IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);

        _serviceProvider = serviceProvider;

        _meter = new Meter(LiteBusOutboxTelemetry.MeterName);

        _meter.CreateObservableGauge(
            LiteBusOutboxTelemetry.QueueDepthInstrumentName,
            ObserveQueueDepth,
            "{message}",
            "Number of outbox messages grouped by status.");

        _meter.CreateObservableGauge(
            LiteBusOutboxTelemetry.ProcessorStateInstrumentName,
            ObserveProcessorState,
            description: "Outbox processor state where 0 is Running, 1 is Paused, and 2 is Draining.");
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

    internal Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        lock (_cacheLock)
        {
            if (!_refreshTask.IsCompleted)
            {
                return _refreshTask;
            }

            _refreshTask = RefreshStatusCountsAsync(cancellationToken);
            return _refreshTask;
        }
    }

    private IEnumerable<Measurement<long>> ObserveQueueDepth()
    {
        var counts = GetStatusCounts();

        foreach (var (status, count) in counts)
        {
            yield return new Measurement<long>(
                count,
                new KeyValuePair<string, object?>(LiteBusOutboxTelemetry.QueueStatusAttributeName, status.ToString()));
        }
    }

    private IEnumerable<Measurement<int>> ObserveProcessorState()
    {
        var control = _serviceProvider.GetService(typeof(IOutboxProcessorControl)) as IOutboxProcessorControl;

        if (control is null)
        {
            yield break;
        }

        yield return new Measurement<int>((int) control.State);
    }

    private IReadOnlyDictionary<OutboxStatus, int> GetStatusCounts()
    {
        lock (_cacheLock)
        {
            if (DateTimeOffset.UtcNow >= _cacheExpiresAt &&
                _refreshTask.IsCompleted &&
                Volatile.Read(ref _disposeState) == 0)
            {
                _refreshTask = RefreshStatusCountsAsync(CancellationToken.None);
            }

            return _cachedCounts;
        }
    }

    private async Task RefreshStatusCountsAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();

        try
        {
            var store = _serviceProvider.GetService(typeof(IOutboxDiagnosticsStore)) as IOutboxDiagnosticsStore;

            if (store is null)
            {
                OutboxDiagnosticsTelemetry.RecordUnavailable();

                lock (_cacheLock)
                {
                    _cachedCounts = EmptyStatusCounts;
                    _cacheExpiresAt = DateTimeOffset.UtcNow.Add(CacheDuration);
                }

                return;
            }

            var counts = await store.GetStatusCountsAsync(cancellationToken).ConfigureAwait(false);

            lock (_cacheLock)
            {
                _cachedCounts = counts;
                _cacheExpiresAt = DateTimeOffset.UtcNow.Add(CacheDuration);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Host startup or shutdown canceled the refresh.
        }
#pragma warning disable CA1031 // Status count probes must tolerate any backing-store failure during metric export.
        catch (Exception)
        {
            OutboxDiagnosticsTelemetry.RecordUnavailable();

            lock (_cacheLock)
            {
                _cachedCounts = EmptyStatusCounts;
                _cacheExpiresAt = DateTimeOffset.UtcNow.Add(CacheDuration);
            }
        }
#pragma warning restore CA1031
    }
}
