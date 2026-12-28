using System;
using System.Diagnostics.Metrics;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Inbox;

/// <summary>
///     Deletes completed inbox messages older than the configured retention period.
/// </summary>
public sealed class InboxCleanupBackgroundService : IBackgroundService
{
    private static readonly Meter CleanupMeter = new(LiteBusInboxTelemetry.MeterName);

    private static readonly Counter<long> CleanupErrorCounter =
        CleanupMeter.CreateCounter<long>(LiteBusInboxTelemetry.CleanupErrorInstrumentName);

    private readonly InboxCleanupHostOptions _hostOptions;

    private static readonly TimeSpan InitialRetryDelay = TimeSpan.FromSeconds(5);

    private readonly ILogger<InboxCleanupBackgroundService> _logger;

    private readonly InboxRetentionCoordinator _retentionCoordinator;

    private readonly IInboxRetentionStore _stateStore;

    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Creates a cleanup service from a retention store, host options, clock, and outcome coordinator.
    /// </summary>
    /// <param name="stateStore">Store that deletes completed rows.</param>
    /// <param name="hostOptions">Loop timing and retention options for cleanup.</param>
    /// <param name="timeProvider">Clock that calculates retention cutoffs.</param>
    /// <param name="retentionCoordinator">Coordinator that records retention cleanup outcomes.</param>
    /// <param name="logger">Optional logger for cleanup diagnostics.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="stateStore" />, <paramref name="hostOptions" />, <paramref name="timeProvider" />, or
    ///     <paramref name="retentionCoordinator" /> is <see langword="null" />.
    /// </exception>
    public InboxCleanupBackgroundService(
        IInboxRetentionStore stateStore,
        InboxCleanupHostOptions hostOptions,
        TimeProvider timeProvider,
        InboxRetentionCoordinator retentionCoordinator,
        ILogger<InboxCleanupBackgroundService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        _stateStore = stateStore;
        ArgumentNullException.ThrowIfNull(hostOptions);
        _hostOptions = hostOptions;
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        ArgumentNullException.ThrowIfNull(retentionCoordinator);
        _retentionCoordinator = retentionCoordinator;
        _logger = logger ?? NullLogger<InboxCleanupBackgroundService>.Instance;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _hostOptions.Validate();

        if (!_hostOptions.Enabled || _hostOptions.Retention is null)
        {
            return;
        }

        var backoff = InitialRetryDelay;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var runAt = _timeProvider.GetUtcNow();
                var cutoff = runAt - _hostOptions.Retention.Value;
                var deleted = await _stateStore.DeleteCompletedOlderThanAsync(cutoff, stoppingToken).ConfigureAwait(false);
                _retentionCoordinator.RecordSuccess(deleted, runAt);
                backoff = InitialRetryDelay;

                if (_hostOptions.Interval > TimeSpan.Zero)
                {
                    await Task.Delay(_hostOptions.Interval, _timeProvider, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

#pragma warning disable CA1031 // Retention cleanup must backoff and retry across any store or network failure.
            catch (Exception exception)
            {
                CleanupErrorCounter.Add(1);
                _retentionCoordinator.RecordFailure(exception.Message, _timeProvider.GetUtcNow());
                InboxCleanupLogMessages.CleanupFailed(_logger, exception, backoff);
                try
                {
                    await Task.Delay(backoff, _timeProvider, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                backoff = TimeSpan.FromMilliseconds(Math.Min(backoff.TotalMilliseconds * 2, _hostOptions.Interval.TotalMilliseconds));
            }
#pragma warning restore CA1031
        }
    }
}
