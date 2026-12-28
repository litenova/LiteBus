using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using Microsoft.Extensions.Logging;

namespace LiteBus.Messaging.Processing;

/// <summary>
///     Pipelined processor that leases a batch, dispatches across parallel workers, and persists each terminal outcome
///     immediately.
/// </summary>
/// <typeparam name="TEnvelope">The leased envelope type processed by the worker.</typeparam>
/// <typeparam name="TOptions">The processor options type.</typeparam>
internal sealed class PipelinedMessageProcessor<TEnvelope, TOptions>
    where TOptions : ProcessorOptions
{
    private readonly TimeProvider _clock;

    private readonly string _leaseOwner;

    private readonly ILeaseRenewable _leaseStore;

    private static readonly TimeSpan LeaseReleaseBudget = TimeSpan.FromSeconds(5);

    private readonly ILogger _logger;

    private readonly IPipelinedMessageProcessorOperations<TEnvelope, TOptions> _operations;

    private readonly TOptions _options;

    public PipelinedMessageProcessor(
        ILeaseRenewable leaseStore,
        TOptions options,
        TimeProvider clock,
        IPipelinedMessageProcessorOperations<TEnvelope, TOptions> operations,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(leaseStore);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(logger);
        _leaseStore = leaseStore;
        _options = options;
        _clock = clock;
        _operations = operations;
        _logger = logger;

        var configuredLeaseOwner = string.IsNullOrWhiteSpace(_options.LeaseOwner)
            ? $"{Environment.MachineName}:{Environment.ProcessId}"
            : _options.LeaseOwner;

        // The opaque session suffix fences processor instances that share a configured owner. A reclaimed row
        // therefore cannot be renewed or completed by the stale processor session.
        _leaseOwner = $"{configuredLeaseOwner}:{Guid.NewGuid():N}";
    }

    /// <summary>
    ///     Processes one batch of due messages.
    /// </summary>
    /// <param name="cancellationToken">A token used to stop leasing or dispatch.</param>
    /// <returns>A pass result that reports how many messages were leased during the pass.</returns>
    public async Task<ProcessorPassResult> ProcessPendingAsync(CancellationToken cancellationToken = default)
    {
        using var passActivity = _operations.StartPassActivity();

        var stopwatch = ProcessorPassStopwatch.StartNew();
        var now = _clock.GetUtcNow();

        var leasedEnvelopes = await _operations.LeasePendingAsync(_leaseOwner, _options, now, cancellationToken)
            .ConfigureAwait(false);

        MessageProcessorLogMessages.LeasedBatch(
            _logger,
            _operations.ProcessorName,
            leasedEnvelopes.Count,
            _leaseOwner);

        _operations.RecordLeasesAcquired(leasedEnvelopes.Count);

        if (leasedEnvelopes.Count == 0)
        {
            return _operations.FinalizePass(
                new ConcurrentProcessorPassAccumulator<TEnvelope>(),
                0,
                stopwatch.GetElapsedTime(),
                passActivity,
                _logger);
        }

        var accumulator = new ConcurrentProcessorPassAccumulator<TEnvelope>();
        using var workerSlots = new SemaphoreSlim(_options.DispatcherConcurrency, _options.DispatcherConcurrency);
        var workers = leasedEnvelopes
            .Select(envelope => RunEnvelopeAsync(envelope, accumulator, workerSlots, cancellationToken))
            .ToArray();

        try
        {
            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.WhenAll(workers).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();

        return _operations.FinalizePass(
            accumulator,
            leasedEnvelopes.Count,
            stopwatch.GetElapsedTime(),
            passActivity,
            _logger);
    }

    private async Task RunEnvelopeAsync(
        TEnvelope envelope,
        ConcurrentProcessorPassAccumulator<TEnvelope> accumulator,
        SemaphoreSlim workerSlots,
        CancellationToken cancellationToken)
    {
        var heartbeatContext = CreateHeartbeatContext(envelope);
        var dispatchCompleted = false;

        try
        {
            await ProcessorLeaseHeartbeat.RunWithHeartbeatAsync(
                    heartbeatContext,
                    async (heartbeatToken, shutdownToken) =>
                    {
                        await workerSlots.WaitAsync(heartbeatToken).ConfigureAwait(false);

                        try
                        {
                            var updated = await _operations.DispatchEnvelopeAsync(envelope, _options, heartbeatToken)
                                .ConfigureAwait(false);
                            dispatchCompleted = true;

                            if (updated is null)
                            {
                                if (cancellationToken.IsCancellationRequested)
                                {
                                    await ReleaseCancelledLeaseAsync(heartbeatContext).ConfigureAwait(false);
                                }

                                return true;
                            }

                            await _operations.PersistTerminalOutcomeAsync(
                                    envelope,
                                    updated,
                                    accumulator,
                                    _options,
                                    _logger,
                                    _options.HonorShutdownTokenOnPersist ? shutdownToken : heartbeatToken)
                                .ConfigureAwait(false);

                            return true;
                        }
                        finally
                        {
                            workerSlots.Release();
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (OperationCanceledException)
        {
            await _operations.PersistLeaseLossOutcomeAsync(
                    envelope,
                    accumulator,
                    _options,
                    _logger,
                    cancellationToken)
                .ConfigureAwait(false);
        }
#pragma warning disable CA1031 // One envelope persistence failure must not abort the entire processor pass.
        catch (Exception) when (!dispatchCompleted)
        {
            throw;
        }
        catch (Exception exception)
        {
            MessageProcessorLogMessages.TerminalPersistenceFailed(
                _logger,
                _operations.GetMessageId(envelope),
                exception);

            _operations.RecordPersistFailed();
        }
#pragma warning restore CA1031
    }

    /// <summary>
    ///     Returns a leased message whose dispatch the processor cancelled, so the cancellation does not spend an attempt.
    /// </summary>
    /// <param name="heartbeatContext">The lease inputs of the cancelled envelope.</param>
    /// <returns>A task that completes when the release finished, failed, or timed out.</returns>
    /// <remarks>
    ///     The pass token is already cancelled when this runs, so the release uses its own short budget. A release that
    ///     fails or times out is logged and otherwise ignored: the lease then expires and the row is reclaimed with the
    ///     attempt counted, which is the outcome a crash would have produced.
    /// </remarks>
    private async Task ReleaseCancelledLeaseAsync(LeaseHeartbeatContext heartbeatContext)
    {
        using var releaseBudget = new CancellationTokenSource(LeaseReleaseBudget);

        try
        {
            var released = await _leaseStore.ReleaseLeaseAsync(
                    new LeaseReleaseRequest(heartbeatContext.MessageId, heartbeatContext.LeaseOwner, heartbeatContext.LeaseGeneration),
                    releaseBudget.Token)
                .ConfigureAwait(false);

            MessageProcessorLogMessages.LeaseReleased(_logger, _operations.ProcessorName, heartbeatContext.MessageId, released);
        }
#pragma warning disable CA1031 // A release is best effort during shutdown; lease expiry is the fallback for any failure.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            MessageProcessorLogMessages.LeaseReleaseFailed(_logger, _operations.ProcessorName, heartbeatContext.MessageId, exception);
        }
    }

    private LeaseHeartbeatContext CreateHeartbeatContext(TEnvelope envelope)
    {
        return new LeaseHeartbeatContext(
            _operations.GetMessageId(envelope),
            _leaseOwner,
            _operations.GetLeaseGeneration(envelope),
            _leaseStore,
            _options.LeaseDuration,
            _options.LeaseHeartbeatInterval,
            _clock,
            _operations.ProcessorName,
            _operations.RecordLeaseLost,
            _logger);
    }
}
