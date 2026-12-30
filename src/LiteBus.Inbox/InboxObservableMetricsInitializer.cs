using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Inbox;

/// <summary>
///     Ensures <see cref="InboxObservableMetrics" /> is constructed during host startup so observable gauges are active.
/// </summary>
internal sealed class InboxObservableMetricsInitializer : IStartupTask
{
    private readonly InboxObservableMetrics _metrics;

    public InboxObservableMetricsInitializer(InboxObservableMetrics metrics)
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
