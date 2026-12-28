using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Transport;

/// <summary>
///     Startup task that resolves <see cref="TransportObservableMetrics" /> so observable gauges are registered.
/// </summary>
public sealed class TransportObservableMetricsInitializer : IStartupTask
{
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    ///     Creates a startup task that resolves transport observable metrics.
    /// </summary>
    /// <param name="serviceProvider">Service provider used to resolve <see cref="TransportObservableMetrics" />.</param>
    /// <exception cref="ArgumentNullException"><paramref name="serviceProvider" /> is <see langword="null" />.</exception>
    public TransportObservableMetricsInitializer(IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        _serviceProvider = serviceProvider;
    }

    /// <inheritdoc />
    public Task RunAsync(CancellationToken cancellationToken = default)
    {
        _ = _serviceProvider.GetService(typeof(TransportObservableMetrics));
        return Task.CompletedTask;
    }
}
