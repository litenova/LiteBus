using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using LiteBus.Transport.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Inbox.Ingress;

/// <summary>
///     Consumes transport messages and accepts them into the inbox store as LiteBus background service work.
/// </summary>
public sealed class TransportInboxIngressConsumer : IBackgroundService, IDisposable
{
    private readonly List<TransportMessage> _batchBuffer = [];

    private readonly object _batchSync = new();

    private readonly IMessageConsumer _consumer;

    private readonly TransportInboxIngressHandler _handler;

    private readonly TransportInboxIngressHostOptions _hostOptions;

    private readonly ILogger<TransportInboxIngressConsumer> _logger;

    private readonly TransportInboxIngressOptions _options;

    private SemaphoreSlim? _batchAdmission;

    private Timer? _batchFlushTimer;

    private Task? _activeBatchFlushTask;

    /// <summary>
    ///     Creates an ingress consumer from a transport source, inbox handler, destination options, and host options.
    /// </summary>
    /// <param name="consumer">Transport consumer that subscribes to the ingress destination.</param>
    /// <param name="handler">Handler that maps deliveries to inbox acceptance.</param>
    /// <param name="options">Destination and safety settings for accepted deliveries.</param>
    /// <param name="hostOptions">Loop timing and enablement settings for the ingress consumer.</param>
    /// <param name="logger">Optional logger for ingress restart diagnostics.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="consumer" />, <paramref name="handler" />, <paramref name="options" />, or
    ///     <paramref name="hostOptions" /> is <see langword="null" />.
    /// </exception>
    public TransportInboxIngressConsumer(
        IMessageConsumer consumer,
        TransportInboxIngressHandler handler,
        TransportInboxIngressOptions options,
        TransportInboxIngressHostOptions hostOptions,
        ILogger<TransportInboxIngressConsumer>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        _consumer = consumer;
        ArgumentNullException.ThrowIfNull(handler);
        _handler = handler;
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        ArgumentNullException.ThrowIfNull(hostOptions);
        _hostOptions = hostOptions;
        _logger = logger ?? NullLogger<TransportInboxIngressConsumer>.Instance;

        options.Safety.Validate();
        hostOptions.Validate();

        if (options.Safety.EnableBatchAccept)
        {
            var capacity = options.Safety.BatchSize;
            _batchAdmission = new SemaphoreSlim(capacity, capacity);
        }
    }

    private static readonly Action<ILogger, string?, string?, string?, Exception> DeliveryDiscardedAfterAcceptFailureMessage =
        LoggerMessage.Define<string?, string?, string?>(
            LogLevel.Warning,
            new EventId(3005, "DeliveryDiscardedAfterAcceptFailure"),
            "Transport inbox ingress delivery discarded after non-requeue acceptance failure. MessageId={MessageId}, Destination={Destination}, CorrelationId={CorrelationId}");

    private static readonly Action<ILogger, int, Exception> BatchAcceptFallbackMessage =
        LoggerMessage.Define<int>(
            LogLevel.Warning,
            new EventId(3006, "BatchAcceptFallback"),
            "Transport inbox ingress batch accept failed; falling back to per-message acceptance for {BatchSize} deliveries.");

    /// <inheritdoc />
    /// <remarks>
    ///     The ingress restart loop uses a broad <see cref="Exception" /> handler because broker SDK faults cannot be
    ///     enumerated safely at the transport boundary. Failures are logged and the consumer loop retries after
    ///     <see cref="TransportInboxIngressHostOptions.RetryPollInterval" />.
    /// </remarks>
    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _hostOptions.Validate();

        if (!_hostOptions.Enabled)
        {
            return;
        }

        var consumerOptions = new TransportConsumerOptions
        {
            Destination = _options.Destination,
            SubscriptionName = _options.SubscriptionName,
            PrefetchCount = _options.PrefetchCount,
            ReceiveBatchSize = _options.ReceiveBatchSize,
            MaxConcurrentCalls = _options.MaxConcurrentCalls,
            MaxInFlightMessages = _options.Safety.MaxInFlightMessages,
            DeclareDestination = _options.DeclareDestination,
            DurableDestination = _options.DurableDestination
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _consumer.StartAsync(consumerOptions, HandleDeliveryAsync, stoppingToken).ConfigureAwait(false);
                await _consumer.WaitUntilStoppedAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

#pragma warning disable CA1031 // Ingress restart boundary records broker faults and retries the consumer loop.
            catch (Exception exception)
            {
                TransportInboxIngressLogMessages.IngressRestarting(_logger, exception);
            }
#pragma warning restore CA1031
            finally
            {
                CancelBatchFlushTimer();

                try
                {
                    await _consumer.StopAsync(CancellationToken.None).ConfigureAwait(false);
                }
                finally
                {
                    await AwaitActiveBatchFlushAsync().ConfigureAwait(false);
                    await FlushBatchBufferAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }

            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            var restartDelay = _hostOptions.RetryPollInterval > TimeSpan.Zero
                ? _hostOptions.RetryPollInterval
                : TransportInboxIngressHostOptions.MinimumRestartDelay;

            try
            {
                await Task.Delay(restartDelay, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>
    ///     Releases the batch timer and admission gate owned by the consumer.
    /// </summary>
    public void Dispose()
    {
        CancelBatchFlushTimer();
        _batchAdmission?.Dispose();
        _batchAdmission = null;
    }

    private async Task HandleDeliveryAsync(TransportMessage message, CancellationToken cancellationToken)
    {
        if (_options.Safety.EnableBatchAccept)
        {
            await HandleDeliveryWithBatchBufferAsync(message, cancellationToken).ConfigureAwait(false);
            return;
        }

        await AcceptAndAcknowledgeAsync(message, cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleDeliveryWithBatchBufferAsync(TransportMessage message, CancellationToken cancellationToken)
    {
        await WaitForBatchAdmissionAsync(cancellationToken).ConfigureAwait(false);

        List<TransportMessage>? batchToFlush = null;
        var admissionReleased = false;

        try
        {
            lock (_batchSync)
            {
                var shouldScheduleFlush = _batchBuffer.Count == 0 && _options.Safety.BatchMaxWait > TimeSpan.Zero;
                _batchBuffer.Add(message);

                if (_batchBuffer.Count >= GetBatchBufferCapacity())
                {
                    batchToFlush = [.. _batchBuffer];
                    _batchBuffer.Clear();
                    CancelBatchFlushTimerUnsafe();
                }
                else if (shouldScheduleFlush)
                {
                    ScheduleBatchFlushTimerUnsafe();
                }
            }

            if (batchToFlush is not null)
            {
                await AcceptAndAcknowledgeBatchAsync(batchToFlush, cancellationToken).ConfigureAwait(false);
                admissionReleased = true;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A cancelled batch flush already released admission for the full batch, and a cancelled
            // admission wait holds no slot, so there is nothing to release on this path.
            throw;
        }
        catch
        {
            if (!admissionReleased)
            {
                ReleaseBatchAdmission();
            }

            throw;
        }
    }

    private void ScheduleBatchFlushTimerUnsafe()
    {
        CancelBatchFlushTimerUnsafe();

        _batchFlushTimer = new Timer(
            static state => ((TransportInboxIngressConsumer) state!).StartBatchFlush(),
            this,
            _options.Safety.BatchMaxWait,
            Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    ///     Starts and records the timer-triggered flush task.
    /// </summary>
    /// <remarks>
    ///     A completed previous aggregate is replaced rather than chained so long-lived consumers do not retain one
    ///     <c>WhenAll</c> node per partial-batch flush until the next restart.
    /// </remarks>
    private void StartBatchFlush()
    {
        lock (_batchSync)
        {
            if (_batchFlushTimer is null)
            {
                return;
            }

            var flushTask = OnBatchFlushTimerElapsedAsync();
            _activeBatchFlushTask = _activeBatchFlushTask is { IsCompleted: false } active
                ? Task.WhenAll(active, flushTask)
                : flushTask;
        }
    }

    private async Task AwaitActiveBatchFlushAsync()
    {
        Task? activeTask;

        lock (_batchSync)
        {
            activeTask = _activeBatchFlushTask;
        }

        if (activeTask is not null)
        {
            await activeTask.ConfigureAwait(false);

            lock (_batchSync)
            {
                if (ReferenceEquals(_activeBatchFlushTask, activeTask))
                {
                    _activeBatchFlushTask = null;
                }
            }
        }
    }

    /// <summary>
    ///     Flushes the batch buffer when the max-wait timer elapses.
    /// </summary>
    /// <returns>A task that completes when the partial batch has been flushed.</returns>
    /// <remarks>
    ///     Batch flush timer failures use a broad <see cref="Exception" /> handler because store and broker faults
    ///     cannot be enumerated safely at the ingress boundary. Failures are logged so partial batches are visible
    ///     without stopping the ingress loop.
    /// </remarks>
    private async Task OnBatchFlushTimerElapsedAsync()
    {
        try
        {
            await FlushBatchBufferAsync(CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Batch flush timer failures can originate from any store or broker fault.
        catch (Exception exception)
        {
            TransportInboxIngressLogMessages.BatchFlushFailed(_logger, exception);
        }
#pragma warning restore CA1031
    }

    private void CancelBatchFlushTimer()
    {
        lock (_batchSync)
        {
            CancelBatchFlushTimerUnsafe();
        }
    }

    private void CancelBatchFlushTimerUnsafe()
    {
        _batchFlushTimer?.Dispose();
        _batchFlushTimer = null;
    }

    private async Task FlushBatchBufferAsync(CancellationToken cancellationToken)
    {
        List<TransportMessage>? batchToFlush;

        lock (_batchSync)
        {
            if (_batchBuffer.Count == 0)
            {
                return;
            }

            batchToFlush = [.. _batchBuffer];
            _batchBuffer.Clear();
            CancelBatchFlushTimerUnsafe();
        }

        await AcceptAndAcknowledgeBatchAsync(batchToFlush, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Accepts one delivery into the inbox and acknowledges the broker delivery.
    /// </summary>
    /// <param name="message">The received transport delivery.</param>
    /// <param name="cancellationToken">Cancels acceptance before the delivery is acknowledged.</param>
    /// <returns>A task that completes when the delivery has been acknowledged.</returns>
    /// <remarks>
    ///     Non-requeue acceptance failures use a broad <see cref="Exception" /> handler because store, contract, and
    ///     serialization faults cannot be enumerated safely at the ingress boundary. Those deliveries are logged and
    ///     discarded so poison messages do not block the consume loop. A shutdown cancellation, bare or wrapped in
    ///     another exception type, rethrows before settlement so the delivery stays unacknowledged, while a
    ///     cancellation that is not host shutdown reaches the acknowledgement policy and returns the delivery to
    ///     the queue.
    /// </remarks>
    private async Task AcceptAndAcknowledgeAsync(TransportMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await _handler.AcceptAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Wrapped shutdown cancellation is detected by chain inspection and rethrown without settlement.
        catch (Exception exception) when (cancellationToken.IsCancellationRequested && IsShutdownCancellation(exception))
        {
            throw;
        }
#pragma warning restore CA1031
        catch (Exception exception) when (IngressAckPolicy.ShouldRequeue(exception, _options.RequeueOnFailure, cancellationToken))
        {
            await message.ReturnToQueueAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

#pragma warning disable CA1031 // Non-requeue acceptance failures are discarded so poison deliveries do not block the loop.
        catch (Exception exception)
        {
            DeliveryDiscardedAfterAcceptFailureMessage(
                _logger,
                message.MessageId,
                message.Destination,
                message.CorrelationId,
                exception);
            await message.DiscardAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
#pragma warning restore CA1031

        await AcknowledgeDeliveryAsync(message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Acknowledges a broker delivery after the inbox store has accepted it.
    /// </summary>
    /// <param name="message">The transport delivery whose broker acknowledgement should be sent.</param>
    /// <param name="cancellationToken">Cancels the acknowledgement before completion.</param>
    /// <returns>A task that completes when the delivery has been acknowledged or returned to the queue.</returns>
    /// <remarks>
    ///     When acknowledgement fails after a successful store accept, the delivery is returned to the queue so broker
    ///     redelivery is absorbed idempotently by the existing inbox row when
    ///     <see cref="TransportInboxIngressSafetyOptions.RequireStableIdentity" /> supplies broker-scoped identity and
    ///     idempotency.
    /// </remarks>
    private async Task AcknowledgeDeliveryAsync(TransportMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await message.AcceptAsync(cancellationToken).ConfigureAwait(false);
        }

#pragma warning disable CA1031 // Broker acknowledgement failures can originate from any transport SDK.
        catch (Exception exception)
        {
            TransportInboxIngressTelemetry.RecordAckFailedAfterAccept();
            TransportInboxIngressLogMessages.AckFailedAfterAccept(_logger, exception);
            await message.ReturnToQueueAsync(cancellationToken).ConfigureAwait(false);
        }
#pragma warning restore CA1031
    }

    /// <summary>
    ///     Accepts a buffered batch into the inbox and acknowledges every broker delivery on success.
    /// </summary>
    /// <param name="messages">The buffered transport deliveries.</param>
    /// <param name="cancellationToken">Cancels acceptance before deliveries are acknowledged.</param>
    /// <returns>A task that completes when the batch has been accepted and acknowledged.</returns>
    /// <remarks>
    ///     Batch accept and settlement failures use broad <see cref="Exception" /> handlers because store and broker
    ///     faults cannot be narrowed without losing isolated handling. Failures are logged before per-message fallback
    ///     acceptance or before settlement continues with the remaining deliveries. Cancellation skips the fallback,
    ///     releases admission for the whole batch, and rethrows so buffered deliveries stay unacknowledged. A
    ///     cancellation raised while the per-message fallback is running aborts the remaining deliveries, releases
    ///     their admission, and rethrows instead of logging each one as a flush failure.
    /// </remarks>
    private async Task AcceptAndAcknowledgeBatchAsync(
        List<TransportMessage> messages,
        CancellationToken cancellationToken)
    {
        try
        {
            await _handler.AcceptBatchAsync(messages, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            for (var index = 0; index < messages.Count; index++)
            {
                ReleaseBatchAdmission();
            }

            throw;
        }
#pragma warning disable CA1031 // Wrapped shutdown cancellation is detected by chain inspection and rethrown without settlement.
        catch (Exception exception) when (cancellationToken.IsCancellationRequested && IsShutdownCancellation(exception))
        {
            for (var index = 0; index < messages.Count; index++)
            {
                ReleaseBatchAdmission();
            }

            throw;
        }
#pragma warning restore CA1031

#pragma warning disable CA1031 // Batch accept failures fall back to per-message acceptance for isolated poison handling.
        catch (Exception exception)
        {
            BatchAcceptFallbackMessage(_logger, messages.Count, exception);

            for (var messageIndex = 0; messageIndex < messages.Count; messageIndex++)
            {
                try
                {
                    await AcceptAndAcknowledgeAsync(messages[messageIndex], cancellationToken).ConfigureAwait(false);
                    ReleaseBatchAdmission();
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // Shutdown cancelled the fallback: release admission for the current and remaining deliveries
                    // so the gate is whole, then rethrow so they stay unacknowledged for broker redelivery.
                    for (var releaseIndex = messageIndex; releaseIndex < messages.Count; releaseIndex++)
                    {
                        ReleaseBatchAdmission();
                    }

                    throw;
                }
                catch (Exception shutdownException) when (cancellationToken.IsCancellationRequested && IsShutdownCancellation(shutdownException))
                {
                    // Wrapped shutdown cancellation ends the fallback like the bare case above: release
                    // admission for the current and remaining deliveries, then rethrow without settlement.
                    for (var releaseIndex = messageIndex; releaseIndex < messages.Count; releaseIndex++)
                    {
                        ReleaseBatchAdmission();
                    }

                    throw;
                }
                catch (Exception settlementException)
                {
                    // Release admission for the complete batch even when a transport cannot settle one delivery.
                    TransportInboxIngressLogMessages.BatchFlushFailed(_logger, settlementException);
                    ReleaseBatchAdmission();
                }
            }

            return;
        }
#pragma warning restore CA1031

        foreach (var message in messages)
        {
            try
            {
                await AcknowledgeDeliveryAsync(message, cancellationToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // One broker settlement failure must not strand later deliveries or admission permits.
            catch (Exception settlementException)
            {
                TransportInboxIngressLogMessages.BatchFlushFailed(_logger, settlementException);
            }
#pragma warning restore CA1031
            finally
            {
                ReleaseBatchAdmission();
            }
        }
    }

    private static bool IsShutdownCancellation(Exception exception)
    {
        var current = IngressAckPolicy.UnwrapException(exception);

        while (current is not null)
        {
            if (current is OperationCanceledException)
            {
                return true;
            }

            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    if (inner is Exception innerException && IsShutdownCancellation(innerException))
                    {
                        return true;
                    }
                }

                return false;
            }

            current = current.InnerException;
        }

        return false;
    }

    private int GetBatchBufferCapacity()
    {
        return _options.Safety.BatchSize;
    }

    private async Task WaitForBatchAdmissionAsync(CancellationToken cancellationToken)
    {
        var admission = _batchAdmission;

        if (admission is null)
        {
            // Batch admission exists whenever batch accept is enabled, so a missing gate means the
            // consumer was disposed. End the delivery the way host shutdown does.
            throw new OperationCanceledException(cancellationToken);
        }

        try
        {
            await admission.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // Disposal can race in-flight deliveries. End the delivery the way host shutdown does.
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private void ReleaseBatchAdmission()
    {
        var admission = _batchAdmission;

        if (admission is null)
        {
            return;
        }

        try
        {
            admission.Release();
        }
        catch (ObjectDisposedException)
        {
            // Disposal can race in-flight deliveries; the gate is gone so there is nothing to release.
        }
    }
}
