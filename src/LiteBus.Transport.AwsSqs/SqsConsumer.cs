using System;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.AwsSqs;

/// <summary>
///     Consumes Amazon SQS deliveries using long polling with manual delete semantics.
/// </summary>
public sealed class SqsConsumer : IMessageConsumer
{
    /// <summary>
    ///     Serializes start and stop operations on the consume loop.
    /// </summary>
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    /// <summary>
    ///     Tracks whether asynchronous disposal has started.
    /// </summary>
    private int _disposed;

    /// <summary>
    ///     Gets the transport options controlling poll and visibility behavior.
    /// </summary>
    private readonly AwsSqsTransportOptions _options;

    /// <summary>
    ///     Gets the SQS client used to receive and acknowledge messages.
    /// </summary>
    private readonly IAmazonSQS _sqsClient;

    /// <summary>
    ///     Gets the time source used for visibility extension delays while handlers run.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Gets the number of consecutive receive batches where every handler failed.
    /// </summary>
    private int _consecutiveFullBatchFailures;

    /// <summary>
    ///     Gets the cancellation source used to stop the active consume loop.
    /// </summary>
    private CancellationTokenSource? _consumeCts;

    /// <summary>
    ///     Gets the background task running the consume loop.
    /// </summary>
    private Task? _consumeTask;

    /// <summary>
    ///     Signals when the active consume loop stops because of shutdown or cancellation.
    /// </summary>
    private TaskCompletionSource _stoppedTcs = CreateStoppedTaskSource();

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqsConsumer" /> class.
    /// </summary>
    /// <param name="sqsClient">The SQS client used to receive and acknowledge messages.</param>
    /// <param name="options">The transport options controlling poll and visibility behavior.</param>
    /// <param name="timeProvider">The time source used for visibility extension delays while handlers run.</param>
    public SqsConsumer(IAmazonSQS sqsClient, AwsSqsTransportOptions options, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(sqsClient);
        ArgumentNullException.ThrowIfNull(options);
        _sqsClient = sqsClient;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task StartAsync(
        TransportConsumerOptions options,
        Func<TransportMessage, CancellationToken, Task> handler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Destination);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.ReceiveBatchSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.ReceiveBatchSize, 10);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxInFlightMessages, 1);

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (_consumeTask is not null)
            {
                throw new InvalidOperationException("The SQS consumer is already started.");
            }

            _stoppedTcs = CreateStoppedTaskSource();
            _consecutiveFullBatchFailures = 0;
            _consumeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _consumeTask = RunConsumeLoopAsync(options, handler, _consumeCts.Token);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     A faulted consume loop is captured into the stop signal instead of thrown here, so the terminal failure
    ///     surfaces through <see cref="WaitUntilStoppedAsync" />. When the caller cancels the stop wait while the
    ///     loop is still running, the loop handles are kept and the stopped signal is not raised, so a later
    ///     <see cref="StopAsync" /> call can finish the drain instead of racing the abandoned loop.
    /// </remarks>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (_consumeCts is null)
            {
                SignalStopped();
                return;
            }

            var consumeCts = _consumeCts;
            var consumeTask = _consumeTask;

            await consumeCts.CancelAsync().ConfigureAwait(false);

            Exception? fault = null;

            if (consumeTask is not null)
            {
                try
                {
                    await consumeTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // The caller abandoned the stop wait. When the loop has not completed yet, the handles stay in
                    // place so a later stop can finish the drain.
                }
                catch (OperationCanceledException)
                {
                    // Expected when cancellation stops the consume loop.
                }
#pragma warning disable CA1031 // A faulted loop surfaces through WaitUntilStoppedAsync, not StopAsync.
                catch (Exception exception)
#pragma warning restore CA1031
                {
                    fault = exception;
                }
            }

            if (consumeTask is not null && !consumeTask.IsCompleted)
            {
                return;
            }

            consumeCts.Dispose();

            if (ReferenceEquals(_consumeCts, consumeCts))
            {
                _consumeCts = null;
                _consumeTask = null;
            }

            SignalStopped(fault);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task WaitUntilStoppedAsync(CancellationToken cancellationToken = default)
    {
        if (_consumeTask is { } consumeTask)
        {
            await consumeTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        await _stoppedTcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    ///     When the consume loop is still running after the stop wait, the lifecycle gate stays alive instead of
    ///     being disposed underneath the abandoned loop.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await StopAsync().ConfigureAwait(false);

        if (_consumeTask is null)
        {
            _lifecycleGate.Dispose();
        }
        else
        {
            // The loop is still running. A later DisposeAsync call retries the stop and the cleanup.
            Interlocked.Exchange(ref _disposed, 0);
        }
    }

    /// <summary>
    ///     Invokes the consumer handler while extending SQS visibility so a long handler keeps its receipt handle alive.
    /// </summary>
    /// <remarks>
    ///     One <c>ChangeMessageVisibility</c> is issued per half visibility timeout through the configured
    ///     <see cref="TimeProvider" />. The requeue delay computed at receive time is unchanged and still applies
    ///     when the handler requests requeue.
    /// </remarks>
    /// <param name="handler">The bounded handler invoked for the delivery.</param>
    /// <param name="transportMessage">The transport delivery passed to the handler.</param>
    /// <param name="brokerMessage">The received SQS message supplying the receipt handle.</param>
    /// <param name="queueUrl">The queue URL owning the receipt handle.</param>
    /// <param name="cancellationToken">The token used to cancel handler execution.</param>
    /// <returns>The settlement outcome observed by the caller.</returns>
    private async Task<TransportConsumerInvocationOutcome> InvokeHandlerWithVisibilityExtensionAsync(
        Func<TransportMessage, CancellationToken, Task<TransportConsumerInvocationOutcome>> handler,
        TransportMessage transportMessage,
        Message brokerMessage,
        string queueUrl,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(transportMessage);
        ArgumentNullException.ThrowIfNull(brokerMessage);
        ArgumentException.ThrowIfNullOrWhiteSpace(queueUrl);

        return await SqsVisibilityHeartbeat.RunWithVisibilityExtensionAsync(
                token => _sqsClient.ChangeMessageVisibilityAsync(
                    new ChangeMessageVisibilityRequest
                    {
                        QueueUrl = queueUrl,
                        ReceiptHandle = brokerMessage.ReceiptHandle,
                        VisibilityTimeout = _options.VisibilityTimeoutSeconds
                    },
                    token),
                SqsVisibilityHeartbeat.ComputeExtensionInterval(_options.VisibilityTimeoutSeconds),
                _timeProvider,
                handlerToken => handler(transportMessage, handlerToken),
                cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Long-polls the configured queue until cancellation is requested.
    /// </summary>
    /// <remarks>
    ///     While a handler runs, message visibility is extended once per half visibility timeout so the receipt
    ///     handle cannot expire mid-handler. When a handler throws, the message visibility is extended using
    ///     exponential backoff derived from <c>ApproximateReceiveCount</c>. When an entire received batch fails,
    ///     poll backoff is applied before the next <c>ReceiveMessage</c> call. A transient receive failure, such as
    ///     throttling, a request timeout, or a broker-side 5xx response, delays with the same poll backoff and the
    ///     loop keeps polling; a permanent service failure faults the loop. A message that cannot be mapped
    ///     because its body or packed headers are malformed is deleted as poison and skipped, so one bad delivery
    ///     cannot stall the loop or every restart after it.
    /// </remarks>
    /// <param name="options">The consumer options for the active subscription.</param>
    /// <param name="handler">The handler invoked for each delivery.</param>
    /// <param name="cancellationToken">The token used to cancel the consume loop.</param>
    /// <returns>A task that completes when the consume loop stops.</returns>
    private async Task RunConsumeLoopAsync(
        TransportConsumerOptions options,
        Func<TransportMessage, CancellationToken, Task> handler,
        CancellationToken cancellationToken)
    {
        var boundedHandler = TransportConsumerHandlerInvoker.CreateBoundedOutcomeHandler(
            handler,
            options.MaxInFlightMessages);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var receiveRequest = new ReceiveMessageRequest
                {
                    QueueUrl = options.Destination,
                    MaxNumberOfMessages = options.ReceiveBatchSize,
                    WaitTimeSeconds = _options.LongPollWaitTimeSeconds,
                    VisibilityTimeout = _options.VisibilityTimeoutSeconds,
                    MessageAttributeNames = ["All"],
                    MessageSystemAttributeNames = ["ApproximateReceiveCount"]
                };

                ReceiveMessageResponse response;

                try
                {
                    response = await _sqsClient.ReceiveMessageAsync(receiveRequest, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (AmazonServiceException exception)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!IsTransientReceiveFailure(exception))
                    {
                        throw;
                    }

                    await WaitForReceiveRetryAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }
                catch (AmazonClientException)
                {
                    // Client-side SDK failures such as timeouts and unreachable endpoints never reached the broker
                    // as a service response, so the loop backs off and keeps polling.
                    cancellationToken.ThrowIfCancellationRequested();

                    await WaitForReceiveRetryAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }
                catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // The SDK request timed out on its own clock while the consume loop token stays live.
                    await WaitForReceiveRetryAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (response.Messages is null || response.Messages.Count == 0)
                {
                    _consecutiveFullBatchFailures = 0;
                    continue;
                }

                var batchFailed = true;

                foreach (var message in response.Messages)
                {
                    var requeueVisibilityTimeout =
                        SqsRequeueBackoff.ComputeRequeueVisibilityTimeout(message, _options);

                    var ackHandlers = new TransportConsumerAckHandlers
                    {
                        AckAsync = token => _sqsClient.DeleteMessageAsync(
                            new DeleteMessageRequest
                            {
                                QueueUrl = options.Destination,
                                ReceiptHandle = message.ReceiptHandle
                            },
                            token),
                        NackAsync = (requeue, token) => requeue
                            ? _sqsClient.ChangeMessageVisibilityAsync(
                                new ChangeMessageVisibilityRequest
                                {
                                    QueueUrl = options.Destination,
                                    ReceiptHandle = message.ReceiptHandle,
                                    VisibilityTimeout = requeueVisibilityTimeout
                                },
                                token)
                            : _sqsClient.DeleteMessageAsync(
                                new DeleteMessageRequest
                                {
                                    QueueUrl = options.Destination,
                                    ReceiptHandle = message.ReceiptHandle
                                },
                                token)
                    };

                    TransportMessage transportMessage;

                    try
                    {
                        transportMessage = SqsMessageMapper.ToTransportMessage(
                            message,
                            options.Destination,
                            ackHandlers);
                    }
                    catch (FormatException)
                    {
                        await DeletePoisonMessageAsync(message, options.Destination, cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                    catch (JsonException)
                    {
                        await DeletePoisonMessageAsync(message, options.Destination, cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                    catch (EncoderFallbackException)
                    {
                        await DeletePoisonMessageAsync(message, options.Destination, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    var outcome = await InvokeHandlerWithVisibilityExtensionAsync(
                            boundedHandler,
                            transportMessage,
                            message,
                            options.Destination,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (outcome == TransportConsumerInvocationOutcome.Handled)
                    {
                        batchFailed = false;
                    }
                }

                if (batchFailed)
                {
                    _consecutiveFullBatchFailures++;
                    var pollBackoff = SqsRequeueBackoff.ComputePollBackoff(_consecutiveFullBatchFailures, _options);

                    if (pollBackoff > TimeSpan.Zero)
                    {
                        await Task.Delay(pollBackoff, cancellationToken).ConfigureAwait(false);
                    }
                }
                else
                {
                    _consecutiveFullBatchFailures = 0;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected during consumer shutdown.
        }
#pragma warning disable CA1031 // Terminal loop failures surface through WaitUntilStoppedAsync; the signal preserves the fault before rethrow.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            SignalStopped(exception);
            throw;
        }
        finally
        {
            SignalStopped();
        }
    }

    /// <summary>
    ///     Records one transient receive failure and delays with the poll backoff schedule before the next poll.
    /// </summary>
    /// <param name="cancellationToken">The token used to cancel the consume loop.</param>
    /// <returns>A task that completes when the retry delay has elapsed.</returns>
    private async Task WaitForReceiveRetryAsync(CancellationToken cancellationToken)
    {
        _consecutiveFullBatchFailures++;
        var pollBackoff = SqsRequeueBackoff.ComputePollBackoff(_consecutiveFullBatchFailures, _options);

        if (pollBackoff > TimeSpan.Zero)
        {
            await Task.Delay(pollBackoff, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Returns whether an SQS service failure is transient and the receive call is worth retrying.
    /// </summary>
    /// <remarks>
    ///     Throttling responses, broker-side 5xx responses, and SDK-marked throttling are transient. Other service
    ///     responses, such as a missing queue or an access denial, are configuration faults that retrying cannot fix.
    /// </remarks>
    /// <param name="exception">The service failure raised by the receive call.</param>
    /// <returns><see langword="true" /> when the receive call should be retried after a delay.</returns>
    private static bool IsTransientReceiveFailure(AmazonServiceException exception)
    {
        var statusCode = (int) exception.StatusCode;

        return statusCode == 429 ||
               statusCode >= 500 ||
               exception.Retryable?.Throttling == true ||
               exception.ErrorCode?.Contains("Throttl", StringComparison.OrdinalIgnoreCase) == true;
    }

    /// <summary>
    ///     Deletes one poison message that can never be mapped to the transport model.
    /// </summary>
    /// <remarks>
    ///     Mapping poison can never be processed, so the message is deleted instead of requeued. Deletion is
    ///     best-effort: a failed delete leaves the message queued for redelivery, and the loop continues with the
    ///     next delivery either way.
    /// </remarks>
    /// <param name="message">The received SQS message that failed mapping.</param>
    /// <param name="queueUrl">The queue URL owning the receipt handle.</param>
    /// <param name="cancellationToken">The token used to cancel the consume loop.</param>
    /// <returns>A task that completes when the poison delete has been attempted.</returns>
    private async Task DeletePoisonMessageAsync(Message message, string queueUrl, CancellationToken cancellationToken)
    {
        try
        {
            await _sqsClient.DeleteMessageAsync(
                new DeleteMessageRequest
                {
                    QueueUrl = queueUrl,
                    ReceiptHandle = message.ReceiptHandle
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Best-effort: an SDK request timeout while the consume loop stays live leaves the poison message queued for redelivery.
        }
        catch (AmazonClientException)
        {
            // Best-effort: the poison message stays queued for redelivery when the delete fails.
        }
    }

    /// <summary>
    ///     Creates a new task source used to observe consumer shutdown.
    /// </summary>
    /// <returns>The task source for the current consume session.</returns>
    private static TaskCompletionSource CreateStoppedTaskSource()
    {
        return new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    ///     Marks the current consume session as stopped.
    /// </summary>
    /// <param name="exception">The broker failure that stopped the session, when one was supplied.</param>
    private void SignalStopped(Exception? exception = null)
    {
        if (exception is not null)
        {
            _stoppedTcs.TrySetException(exception);
            return;
        }

        _stoppedTcs.TrySetResult();
    }
}
