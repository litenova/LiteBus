using System;
using System.Threading;
using System.Threading.Tasks;
using Confluent.Kafka;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Transport.Kafka;

/// <summary>
///     Consumes Kafka records with manual offset commit after handler acknowledgement.
/// </summary>
/// <remarks>
///     Each instance owns its <see cref="IConsumer{TKey,TValue}" />: the client holds single-subscription state and
///     is not thread-safe, so a client must never be shared across consumers. <see cref="StopAsync" /> closes the
///     owned client for a prompt group leave, and <see cref="DisposeAsync" /> disposes it. A closed client cannot
///     be reused, so when this consumer was built from a consumer factory the next <see cref="StartAsync" />
///     creates a fresh client through that factory and disposes the closed one. When a single client was injected
///     directly, a start after the client was closed fails instead of reusing the closed client.
///     <see cref="TransportMessage.ReturnToQueueAsync" /> seeks to the failed offset so the record is consumed again
///     before the offset is committed. <see cref="TransportMessage.AcceptAsync" /> commits the offset. Processors must
///     treat Kafka deliveries as at-least-once and make handlers idempotent.
/// </remarks>
public sealed class KafkaConsumer : IMessageConsumer
{
    /// <summary>
    ///     Gets the current owned Kafka consumer used to read topic records.
    /// </summary>
    /// <remarks>
    ///     The field is replaced with a fresh instance on a start after <see cref="StopAsync" /> closed the previous
    ///     instance, when a consumer factory was supplied at construction.
    /// </remarks>
    private IConsumer<string, byte[]> _consumer;

    /// <summary>
    ///     Gets the factory that creates a fresh consumer for a start after the current consumer was closed.
    /// </summary>
    /// <remarks>
    ///     The value is <see langword="null" /> when a single consumer instance was injected directly, so a start
    ///     after that instance was closed is refused instead of reusing it.
    /// </remarks>
    private readonly Func<IConsumer<string, byte[]>>? _consumerFactory;

    /// <summary>
    ///     Serializes start and stop operations on the consume loop.
    /// </summary>
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    /// <summary>
    ///     Tracks whether asynchronous disposal has started.
    /// </summary>
    private int _disposed;

    /// <summary>
    ///     Tracks repeated seek failures and computes consume delays between retries.
    /// </summary>
    private readonly KafkaSeekBackoff _seekBackoff;

    /// <summary>
    ///     Gets the cancellation source used to stop the active consume loop.
    /// </summary>
    private CancellationTokenSource? _consumeCts;

    /// <summary>
    ///     Gets the background task running the consume loop.
    /// </summary>
    private Task? _consumeTask;

    /// <summary>
    ///     Gets a value indicating whether the current consumer was closed and must be replaced before the next start.
    /// </summary>
    private bool _consumerClosed;

    /// <summary>
    ///     Gets the delay to apply before the next consume call after a seek retry.
    /// </summary>
    private TimeSpan _pendingConsumeDelay;

    /// <summary>
    ///     Signals when the active consume loop stops because of shutdown or cancellation.
    /// </summary>
    private TaskCompletionSource _stoppedTcs = CreateStoppedTaskSource();

    /// <summary>
    ///     The maximum time one <see cref="IConsumer{TKey,TValue}.Consume(TimeSpan)" /> call may block while waiting
    ///     for records or shutdown.
    /// </summary>
    private static readonly TimeSpan ConsumePollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>
    ///     The delay before polling again after a transient consume error that leaves the client usable.
    /// </summary>
    private static readonly TimeSpan ConsumeErrorBackoff = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Initializes a new instance of the <see cref="KafkaConsumer" /> class.
    /// </summary>
    /// <remarks>
    ///     Ownership of <paramref name="consumer" /> transfers to this instance. <see cref="StopAsync" /> closes it,
    ///     and a closed consumer cannot be reused, so a <see cref="StartAsync" /> call after a stop that closed it
    ///     fails. Create a new <see cref="KafkaConsumer" /> instance to consume again, or use a factory supplied
    ///     through the internal factory constructor.
    /// </remarks>
    /// <param name="consumer">The Kafka consumer used to read topic records. Ownership transfers to this instance.</param>
    /// <param name="options">The connection settings controlling seek backoff behavior.</param>
    public KafkaConsumer(IConsumer<string, byte[]> consumer, KafkaTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        ArgumentNullException.ThrowIfNull(options);
        _consumer = consumer;
        _seekBackoff = new KafkaSeekBackoff(options);
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="KafkaConsumer" /> class from a consumer factory.
    /// </summary>
    /// <remarks>
    ///     The factory creates the first owned consumer during construction. Each later <see cref="StartAsync" />
    ///     call after <see cref="StopAsync" /> closed the current consumer asks the factory for a fresh instance,
    ///     because a closed Confluent consumer cannot subscribe or consume again.
    /// </remarks>
    /// <param name="consumerFactory">The factory that creates each owned Kafka consumer instance.</param>
    /// <param name="options">The connection settings controlling seek backoff behavior.</param>
    internal KafkaConsumer(Func<IConsumer<string, byte[]>> consumerFactory, KafkaTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(consumerFactory);
        ArgumentNullException.ThrowIfNull(options);
        _consumerFactory = consumerFactory;
        _consumer = CreateConsumer(consumerFactory);
        _seekBackoff = new KafkaSeekBackoff(options);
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
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxInFlightMessages, 1);

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (_consumeTask is not null)
            {
                throw new InvalidOperationException("The Kafka consumer is already started.");
            }

            if (_consumerClosed)
            {
                ReplaceClosedConsumer();
            }

            _stoppedTcs = CreateStoppedTaskSource();
            _consumeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var consumeToken = _consumeCts.Token;

            // Consume blocks the calling thread, so the loop runs on the thread pool; started inline, StartAsync would
            // not return until the first record arrived.
            _consumeTask = Task.Run(() => RunConsumeLoopAsync(options, handler, consumeToken), CancellationToken.None);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    ///     Gets or sets the maximum time to wait for the consume loop to exit after cancellation is requested.
    /// </summary>
    /// <remarks>
    ///     The value is internal and settable so tests can reach the stop-wait timeout path without waiting for the
    ///     production timeout. Production code keeps the default of thirty seconds.
    /// </remarks>
    internal static TimeSpan StopWaitTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     The maximum time to wait for a blocking <see cref="IConsumer{TKey,TValue}.Close" /> call during teardown.
    /// </summary>
    private static readonly TimeSpan CloseWaitTimeout = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    /// <remarks>
    ///     A faulted consume loop is captured into the stop signal instead of thrown here, so the terminal failure
    ///     surfaces through <see cref="WaitUntilStoppedAsync" />. The owned client is closed for a prompt group leave
    ///     once the loop exits. When the stop wait is abandoned by caller cancellation or by timeout while the loop
    ///     is still running, the loop handles are kept and the stopped signal is not raised, so a later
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
            var abandoned = false;

            if (consumeTask is not null)
            {
                var closedToUnblock = false;

                try
                {
                    await consumeTask.WaitAsync(StopWaitTimeout, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    await CloseConsumerAsync().ConfigureAwait(false);
                    closedToUnblock = true;

                    try
                    {
                        await consumeTask.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        // The consume loop may still be blocked in native code. The handles stay in place so a
                        // later stop can finish the drain instead of racing the abandoned loop.
                        abandoned = true;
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
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // Host shutdown cancelled the stop wait. When the loop has not completed yet, the handles stay
                    // in place so a later stop can finish the drain.
                    abandoned = !consumeTask.IsCompleted;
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

                if (!abandoned && !closedToUnblock && !cancellationToken.IsCancellationRequested)
                {
                    await CloseConsumerAsync().ConfigureAwait(false);
                }
            }

            if (abandoned || (consumeTask is not null && !consumeTask.IsCompleted))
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
    ///     When the stop wait times out while the consume loop is still running, the owned client and the lifecycle
    ///     gate stay alive instead of being disposed underneath the abandoned loop.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            await StopAsync().ConfigureAwait(false);
        }
        finally
        {
            if (_consumeTask is null)
            {
                _consumer.Dispose();
                _lifecycleGate.Dispose();
            }
            else
            {
                // The loop is still running. A later DisposeAsync call retries the stop and the cleanup.
                Interlocked.Exchange(ref _disposed, 0);
            }
        }
    }

    /// <summary>
    ///     Reads records from the subscribed topic until cancellation is requested.
    /// </summary>
    /// <remarks>
    ///     Transient consume errors leave the client usable, so the loop backs off briefly and keeps polling; only a
    ///     fatal error faults the loop. A requeue nack retries a transient seek failure with the seek backoff schedule
    ///     until the seek succeeds or shutdown cancels the retry.
    /// </remarks>
    /// <param name="options">The consumer options for the active subscription.</param>
    /// <param name="handler">The handler invoked for each record.</param>
    /// <param name="cancellationToken">The token used to cancel the consume loop.</param>
    /// <returns>A task that completes when the consume loop stops.</returns>
    private async Task RunConsumeLoopAsync(
        TransportConsumerOptions options,
        Func<TransportMessage, CancellationToken, Task> handler,
        CancellationToken cancellationToken)
    {
        var boundedHandler = TransportConsumerHandlerInvoker.CreateBoundedHandler(
            handler,
            options.MaxInFlightMessages);

        try
        {
            _consumer.Subscribe(options.Destination);

            while (!cancellationToken.IsCancellationRequested)
            {
                if (_pendingConsumeDelay > TimeSpan.Zero)
                {
                    await Task.Delay(_pendingConsumeDelay, cancellationToken).ConfigureAwait(false);
                    _pendingConsumeDelay = TimeSpan.Zero;
                }

                ConsumeResult<string, byte[]>? result;

                try
                {
                    result = _consumer.Consume(ConsumePollInterval);
                }
                catch (ConsumeException exception) when (exception.Error is not null && !exception.Error.IsFatal)
                {
                    // The client recovers from a transient broker error by itself; faulting here would stall
                    // raw-host consumers until manual intervention.
                    await Task.Delay(ConsumeErrorBackoff, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (result is null)
                {
                    continue;
                }

                var offset = result.TopicPartitionOffset;

                var ackHandlers = new TransportConsumerAckHandlers
                {
                    AckAsync = _ =>
                    {
                        _seekBackoff.RecordCommit(offset);
                        CommitOffset(result);
                        return Task.CompletedTask;
                    },
                    NackAsync = async (requeue, token) =>
                    {
                        if (requeue)
                        {
                            await SeekWithRetryAsync(offset, token).ConfigureAwait(false);
                        }
                        else
                        {
                            _seekBackoff.RecordCommit(offset);
                            CommitOffset(result);
                        }
                    }
                };

                var transportMessage = KafkaMessageMapper.ToTransportMessage(
                    result,
                    options.Destination,
                    ackHandlers,
                    _seekBackoff.IsRedelivery(offset));

                await boundedHandler(transportMessage, cancellationToken).ConfigureAwait(false);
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
    ///     Commits the offset for one consumed record.
    /// </summary>
    /// <param name="result">The consumed record whose offset should be committed.</param>
    private void CommitOffset(ConsumeResult<string, byte[]> result)
    {
        _consumer.Commit(result);
    }

    /// <summary>
    ///     Seeks to the failed offset, retrying transient seek failures with backoff until success or cancellation.
    /// </summary>
    /// <remarks>
    ///     Seek throws <see cref="KafkaException" /> when the assigned partition was revoked during a rebalance. A
    ///     fatal error is rethrown so the loop faults; a transient failure delays with the seek backoff schedule and
    ///     retries, so a rebalance coinciding with a handler failure redelivers instead of killing the consumer.
    /// </remarks>
    /// <param name="offset">The offset to seek back to.</param>
    /// <param name="cancellationToken">The token used to cancel seek retries.</param>
    /// <returns>A task that completes when the seek succeeds.</returns>
    private async Task SeekWithRetryAsync(TopicPartitionOffset offset, CancellationToken cancellationToken)
    {
        TimeSpan? lastRetryDelay = null;

        while (true)
        {
            try
            {
                _consumer.Seek(offset);
                break;
            }
            catch (KafkaException exception) when (!IsFatalKafkaError(exception))
            {
                lastRetryDelay = _seekBackoff.RecordSeek(offset);
                await Task.Delay(lastRetryDelay.Value, cancellationToken).ConfigureAwait(false);
            }
        }

        _pendingConsumeDelay = lastRetryDelay ?? _seekBackoff.RecordSeek(offset);
    }

    /// <summary>
    ///     Returns whether a Kafka client error is fatal and the client cannot recover from it.
    /// </summary>
    /// <param name="exception">The Kafka client exception to inspect.</param>
    /// <returns><see langword="true" /> when the error is fatal; otherwise, <see langword="false" />.</returns>
    private static bool IsFatalKafkaError(KafkaException exception)
    {
        return exception.Error is not null && exception.Error.IsFatal;
    }

    /// <summary>
    ///     Closes the owned client without failing teardown when the close cannot complete.
    /// </summary>
    /// <returns>A task that completes when the close attempt finishes.</returns>
    private async Task CloseConsumerAsync()
    {
        _consumerClosed = true;

        try
        {
            await Task.Run(() => _consumer.Close(), CancellationToken.None)
                .WaitAsync(CloseWaitTimeout, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Close is best-effort when the consume loop does not exit promptly.
        }
        catch (KafkaException)
        {
            // Close is best-effort; a failed group leave must not fail host shutdown.
        }
        catch (ObjectDisposedException)
        {
            // The owned client was already released; there is nothing left to close.
        }
    }

    /// <summary>
    ///     Replaces the closed consumer with a fresh instance from the consumer factory before the next start.
    /// </summary>
    /// <remarks>
    ///     The fresh instance is created before the closed one is disposed, so a factory failure keeps the closed
    ///     state and a later start can retry. When no factory was supplied, the start is refused because the single
    ///     injected consumer was already closed.
    /// </remarks>
    private void ReplaceClosedConsumer()
    {
        if (_consumerFactory is null)
        {
            throw new InvalidOperationException(
                "The Kafka consumer was closed when it stopped and cannot be restarted because no consumer factory was supplied. Create a new KafkaConsumer instance to consume again.");
        }

        var previousConsumer = _consumer;
        _consumer = CreateConsumer(_consumerFactory);
        _consumerClosed = false;
        _pendingConsumeDelay = TimeSpan.Zero;
        previousConsumer.Dispose();
    }

    /// <summary>
    ///     Creates one consumer instance through the supplied factory.
    /// </summary>
    /// <param name="consumerFactory">The factory that creates the consumer instance.</param>
    /// <returns>The consumer instance created by the factory.</returns>
    private static IConsumer<string, byte[]> CreateConsumer(Func<IConsumer<string, byte[]>> consumerFactory)
    {
        ArgumentNullException.ThrowIfNull(consumerFactory);

        return consumerFactory() ??
               throw new InvalidOperationException("The Kafka consumer factory returned null.");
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
