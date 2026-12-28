using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Runtime.Extensions.Hosting;

/// <summary>
///     Adapts a single manifest <see cref="IBackgroundService" /> to <see cref="IHostedService" /> for manual test
///     execution without running the full host orchestrator.
/// </summary>
internal sealed class BackgroundServiceHostWrapper : IHostedService
{
    private readonly IBackgroundService _backgroundService;

    private readonly ILogger<BackgroundServiceHostWrapper> _logger;

    private Task? _executeTask;

    private CancellationTokenSource? _stoppingCts;

    public BackgroundServiceHostWrapper(IBackgroundService backgroundService, ILogger<BackgroundServiceHostWrapper>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(backgroundService);

        _backgroundService = backgroundService;
        _logger = logger ?? NullLogger<BackgroundServiceHostWrapper>.Instance;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stoppingCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _executeTask = _backgroundService.ExecuteAsync(_stoppingCts.Token);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_stoppingCts is not null)
            {
                await _stoppingCts.CancelAsync().ConfigureAwait(false);
            }

            if (_executeTask is not null)
            {
                try
                {
                    await _executeTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_stoppingCts?.IsCancellationRequested == true && _executeTask.IsCanceled)
                {
                    // The wrapper asked the loop to stop and the loop ended canceled: normal shutdown.
                }
                catch (OperationCanceledException) when (!_executeTask.IsCompleted)
                {
                    var serviceType = _backgroundService.GetType();
                    BackgroundServiceHostWrapperLogMessages.LoopAbandoned(
                        _logger,
                        serviceType.FullName ?? serviceType.Name);
                }
            }
        }
        finally
        {
            _stoppingCts?.Dispose();
            _stoppingCts = null;
        }
    }
}
