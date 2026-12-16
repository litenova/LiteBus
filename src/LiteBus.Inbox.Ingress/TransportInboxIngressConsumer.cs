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
    /// <summary>
    ///     The buffered deliveries waiting for a batch accept flush.
    /// </summary>
    private readonly List<TransportMessage> _batchBuffer = [];

    /// <summary>
    ///     The lock that serializes access to the optional batch accept buffer.
    /// </summary>
    private readonly object _batchSync = new();

    /// <summary>
    ///     Gets the transport consumer used to subscribe to the ingress destination.
    /// </summary>
    private readonly IMessageConsumer _consumer;

    /// <summary>
    ///     Gets the handler that maps deliveries to inbox acceptance through <see cref="TransportInboxIngressHandler" />.
    /// </summary>
    private readonly TransportInboxIngressHandler _handler;

    /// <summary>
    ///     Gets the hosting options that control whether the ingress loop is enabled.
    /// </summary>
    private readonly TransportInboxIngressHostOptions _hostOptions;

    /// <summary>
    ///     Gets the logger used for ingress restart diagnostics.
    /// </summary>
    private readonly ILogger<TransportInboxIngressConsumer> _logger;

    /// <summary>
    ///     Gets the ingress destination and consumer settings.
    /// </summary>
    private readonly TransportInboxIngressOptions _options;

    /// <summary>
    ///     Limits buffered deliveries to <see cref="TransportInboxIngressSafetyOptions.BatchSize" /> while a flush is
    ///     in progress.
    /// </summary>
    private SemaphoreSlim? _batchAdmission;

    /// <summary>
    ///     The timer that flushes partial batches after <see cref="TransportInboxIngressSafetyOptions.BatchMaxWait" />.
    /// </summary>
    private Timer? _batchFlushTimer;

    /// <summary>
    ///     Tracks the timer-triggered flush so shutdown can await work that already started.
    /// </summary>
    private Task? _activeBatchFlushTask;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TransportInboxIngressConsumer" /> class.
    /// </summary>
    /// <param name="consumer">The transport consumer used to subscribe to the ingress destination.</param>
    /// <param name="handler">The handler that maps deliveries to inbox acceptance.</param>
    /// <param name="options">The ingress destination and consumer settings.</param>
    /// <param name="hostOptions">The hosting options that control whether the ingress loop is enabled.</param>
    /// <param name="logger">The optional logger for ingress restart diagnostics.</param>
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

    /// <summary>
    ///     The delegate that writes the delivery discard event after a non-requeue acceptance failure.
    /// </summary>
    private static readonly Action<ILogger, string?, string?, string?, Exception> DeliveryDiscardedAfterAcceptFailureMessage =
        LoggerMessage.Define<string?, string?, string?>(
            LogLevel.Warning,
            new EventId(3005, "DeliveryDiscardedAfterAcceptFailure"),
            "Transport inbox ingress delivery discarded after non-requeue acceptance failure. MessageId={MessageId}, Destination={Destination}, CorrelationId={CorrelationId}");

    /// <summary>
    ///     The delegate that writes the batch accept fallback event.
    /// </summary>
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
    ///     Releases the batch timer and admission gate owned by this consumer instance.
    /// </summary>
    public void Dispose()
    {
        CancelBatchFlushTimer();
        _batchAdmission?.Dispose();
        _batchAdmission = null;
    }

    /// <summary>
    ///     Accepts one transport delivery into the inbox and acknowledges the broker delivery.
    /// </summary>
    /// <param name="message">The received transport delivery.</param>
    /// <param name="cancellationToken">The token used to cancel acceptance.</param>
    /// <returns>A task that completes when the delivery has been acknowledged.</returns>
    private async Task HandleDeliveryAsync(TransportMessage message, CancellationToken cancellationToken)
    {
        if (_options.Safety.EnableBatchAccept)
        {
            await HandleDeliveryWithBatchBufferAsync(message, cancellationToken).ConfigureAwait(false);
            return;
        }

        await AcceptAndAcknowledgeAsync(message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Buffers a delivery until the prefetch threshold is reached, then accepts and acknowledges as a batch.
    /// </summary>
    /// <param name="message">The received transport delivery.</param>
    /// <param name="cancellationToken">The token used to cancel acceptance.</param>
    /// <returns>A task that completes when the delivery is buffered or flushed.</returns>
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

    /// <summary>
    ///     Schedules a timer flush for the current partial batch buffer.
    /// </summary>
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

    /// <summary>
    ///     Waits for a timer-triggered flush that was already started.
    /// </summary>
    /// <returns>A task that completes when the active timer flush has finished.</returns>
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

    /// <summary>
    ///     Cancels the active batch flush timer when the consumer stops or the buffer is flushed by size.
    /// </summary>
    private void CancelBatchFlushTimer()
    {
        lock (_batchSync)
        {
            CancelBatchFlushTimerUnsafe();
        }
    }

    /// <summary>
    ///     Cancels the active batch flush timer without acquiring the batch lock.
    /// </summary>
    private void CancelBatchFlushTimerUnsafe()
    {
        _batchFlushTimer?.Dispose();
        _batchFlushTimer = null;
    }

    /// <summary>
    ///     Flushes any buffered deliveries still waiting for a batch accept call.
    /// </summary>
    /// <param name="cancellationToken">The token used to cancel acceptance.</param>
    /// <returns>A task that completes when the buffer is empty.</returns>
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
    /// <param name="cancellationToken">The token used to cancel acceptance.</param>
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
    /// <param name="cancellationToken">The token used to cancel the acknowledgement.</param>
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
    /// <param name="cancellationToken">The token used to cancel acceptance.</param>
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

    /// <summary>
    ///     Determines whether an exception chain contains a cancellation.
    /// </summary>
    /// <param name="exception">The exception thrown while accepting the delivery.</param>
    /// <returns>
    ///     <see langword="true" /> when the unwrapped exception, its inner chain, or an aggregate branch contains
    ///     an <see cref="OperationCanceledException" />; otherwise <see langword="false" />.
    /// </returns>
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

    /// <summary>
    ///     Gets the maximum number of deliveries that may wait in the batch buffer.
    /// </summary>
    /// <returns>The configured provider-neutral batch size.</returns>
    private int GetBatchBufferCapacity()
    {
        return _options.Safety.BatchSize;
    }

    /// <summary>
    ///     Blocks until a batch admission slot is available or cancellation is requested.
    /// </summary>
    /// <param name="cancellationToken">The token used to cancel admission.</param>
    /// <returns>A task that completes when the delivery may be buffered.</returns>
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

    /// <summary>
    ///     Releases one batch admission slot after a buffered delivery is acknowledged or rejected.
    /// </summary>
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
