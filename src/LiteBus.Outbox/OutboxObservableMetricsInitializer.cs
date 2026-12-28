using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Outbox;

/// <summary>
///     Ensures <see cref="OutboxObservableMetrics" /> is constructed during host startup so observable gauges are active.
/// </summary>
internal sealed class OutboxObservableMetricsInitializer : IStartupTask
{
    private readonly OutboxObservableMetrics _metrics;

    public OutboxObservableMetricsInitializer(OutboxObservableMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        _metrics = metrics;
    }

    /// <inheritdoc />
    public Task RunAsync(CancellationToken cancellationToken = default)
    {
        return _metrics.RefreshAsync(cancellationToken);
    }
}
