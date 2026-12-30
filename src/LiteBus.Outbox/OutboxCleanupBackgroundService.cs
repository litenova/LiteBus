using System;
using System.Diagnostics.Metrics;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Outbox;

/// <summary>
///     Deletes published outbox messages older than the configured retention period.
/// </summary>
public sealed class OutboxCleanupBackgroundService : IBackgroundService
{
    private static readonly Meter CleanupMeter = new(LiteBusOutboxTelemetry.MeterName);

    private static readonly Counter<long> CleanupErrorCounter =
        CleanupMeter.CreateCounter<long>(LiteBusOutboxTelemetry.CleanupErrorInstrumentName);

    private readonly OutboxCleanupHostOptions _hostOptions;

    private static readonly TimeSpan InitialRetryDelay = TimeSpan.FromSeconds(5);

    private readonly ILogger<OutboxCleanupBackgroundService> _logger;

    private readonly OutboxRetentionCoordinator _retentionCoordinator;

    private readonly IOutboxRetentionStore _stateStore;

    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Creates an <see cref="OutboxCleanupBackgroundService" /> from the supplied retention store, host
    ///     <paramref name="hostOptions" />, clock, coordinator, and <paramref name="logger" />.
    /// </summary>
    /// <param name="stateStore">Store used to delete published rows.</param>
    /// <param name="hostOptions">Loop timing and retention options for cleanup.</param>
    /// <param name="timeProvider">Clock used to calculate retention cutoffs.</param>
    /// <param name="retentionCoordinator">Coordinator that records retention cleanup outcomes.</param>
    /// <param name="logger">Logger for cleanup diagnostics, or <see langword="null" /> to discard it.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="stateStore" />, <paramref name="hostOptions" />, <paramref name="timeProvider" />, or
    ///     <paramref name="retentionCoordinator" /> is <see langword="null" />.
    /// </exception>
    public OutboxCleanupBackgroundService(
        IOutboxRetentionStore stateStore,
        OutboxCleanupHostOptions hostOptions,
        TimeProvider timeProvider,
        OutboxRetentionCoordinator retentionCoordinator,
        ILogger<OutboxCleanupBackgroundService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(stateStore);

        _stateStore = stateStore;
        ArgumentNullException.ThrowIfNull(hostOptions);

        _hostOptions = hostOptions;
        ArgumentNullException.ThrowIfNull(timeProvider);

        _timeProvider = timeProvider;
        ArgumentNullException.ThrowIfNull(retentionCoordinator);

        _retentionCoordinator = retentionCoordinator;
        _logger = logger ?? NullLogger<OutboxCleanupBackgroundService>.Instance;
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
                var deleted = await _stateStore.DeletePublishedOlderThanAsync(cutoff, stoppingToken).ConfigureAwait(false);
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
                OutboxCleanupLogMessages.CleanupFailed(_logger, exception, backoff);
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
