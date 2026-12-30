using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Hosting;

namespace LiteBus.Runtime.Extensions.Hosting;

/// <summary>
///     Runs manifest startup tasks sequentially, then executes background service loops after all startup tasks succeed.
/// </summary>
internal sealed class LiteBusHostOrchestrator : BackgroundService
{
    private readonly IHostApplicationLifetime? _applicationLifetime;

    private readonly IReadOnlyList<IBackgroundService> _backgroundServices;

    private readonly IReadOnlyList<IStartupTask> _startupTasks;

    public LiteBusHostOrchestrator(
        IReadOnlyList<IStartupTask> startupTasks,
        IReadOnlyList<IBackgroundService> backgroundServices,
        IHostApplicationLifetime? applicationLifetime = null)
    {
        ArgumentNullException.ThrowIfNull(startupTasks);
        ArgumentNullException.ThrowIfNull(backgroundServices);

        _startupTasks = startupTasks;
        _backgroundServices = backgroundServices;
        _applicationLifetime = applicationLifetime;
    }

    /// <inheritdoc />
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var startupTask in _startupTasks)
        {
            await startupTask.RunAsync(cancellationToken).ConfigureAwait(false);
        }

        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var backgroundTasks = _backgroundServices
            .Select(service => ExecuteBackgroundServiceAsync(service, stoppingToken))
            .ToArray();

        await Task.WhenAll(backgroundTasks).ConfigureAwait(false);
    }

    private async Task ExecuteBackgroundServiceAsync(
        IBackgroundService backgroundService,
        CancellationToken stoppingToken)
    {
        try
        {
            await backgroundService.ExecuteAsync(stoppingToken).ConfigureAwait(false);
        }
        // Expected when host shutdown cancels the background service loop.
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

#pragma warning disable CA1031 // This host boundary must stop the application for every unexpected loop failure.
        catch (Exception)
        {
            _applicationLifetime?.StopApplication();
            throw;
        }
#pragma warning restore CA1031
    }
}
