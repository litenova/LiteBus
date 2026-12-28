using System;
using System.Threading;
using System.Threading.Channels;
using LiteBus.Transport.Abstractions;
using System.Threading.Tasks;

namespace LiteBus.Transport.InMemory;

/// <summary>
///     Consumes deliveries from the in-memory channel broker with manual acknowledgement.
/// </summary>
/// <remarks>
///     A handler that throws, or returns without settling the delivery, returns the delivery to the channel for
///     redelivery. A handler that rejects a message without throwing calls
///     <see cref="TransportMessage.ReturnToQueueAsync" /> or <see cref="TransportMessage.DiscardAsync" /> explicitly.
///     Broker transports leave retry and dead-letter policy to the broker.
/// </remarks>
public sealed class InMemoryConsumer : IMessageConsumer
{
    private readonly InMemoryTransportBroker _broker;

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    private int _disposed;

    private CancellationTokenSource? _consumeCts;

    private Task? _consumeTask;

    private TaskCompletionSource _stoppedTcs = CreateStoppedTaskSource();

    /// <summary>
    ///     Creates an in-memory consumer over a shared broker.
    /// </summary>
    /// <param name="broker">Shared broker supplying the destination channel readers.</param>
    /// <exception cref="ArgumentNullException"><paramref name="broker" /> is <see langword="null" />.</exception>
    public InMemoryConsumer(InMemoryTransportBroker broker)
    {
        ArgumentNullException.ThrowIfNull(broker);
        _broker = broker;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     The caller token cancels startup only. The consume loop runs on a subscription-owned source, so cancelling
    ///     or disposing the startup token after startup does not stop deliveries.
    /// </remarks>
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
                throw new InvalidOperationException("The in-memory consumer is already started.");
            }

            _stoppedTcs = CreateStoppedTaskSource();
            _consumeCts = new CancellationTokenSource();
            var endpoint = _broker.GetOrCreateEndpoint(options.Destination);
            _consumeTask = RunConsumeLoopAsync(
                endpoint,
                handler,
                options.MaxInFlightMessages,
                _consumeCts.Token);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <inheritdoc />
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

            try
            {
                await consumeCts.CancelAsync().ConfigureAwait(false);

                if (_consumeTask is not null)
                {
                    try
                    {
                        await _consumeTask.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected when cancellation stops the consume loop.
                    }
                    catch (ChannelClosedException)
                    {
                        // Expected when the destination channel completed while a delivery was unsettled.
                    }
                    catch (ObjectDisposedException)
                    {
                        // Expected when the broker was reset or disposed during shutdown.
                    }
                }
            }
            finally
            {
                consumeCts.Dispose();
                _consumeCts = null;
                _consumeTask = null;
                SignalStopped();
            }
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
            try
            {
                await consumeTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                // The destination channel completed; the session is stopped rather than failed.
            }
            catch (ObjectDisposedException)
            {
                // The broker was reset or disposed; the session is stopped rather than failed.
            }
            return;
        }

        await _stoppedTcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await StopAsync().ConfigureAwait(false);
        _lifecycleGate.Dispose();
    }

    private async Task RunConsumeLoopAsync(
        InMemoryDestinationEndpoint endpoint,
        Func<TransportMessage, CancellationToken, Task> handler,
        int maxInFlightMessages,
        CancellationToken cancellationToken)
    {
        var reader = endpoint.Reader;
        var boundedHandler = TransportConsumerHandlerInvoker.CreateBoundedHandler(
            handler,
            maxInFlightMessages);

        try
        {
            while (await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (reader.TryRead(out var delivery))
                {
                    var settlement = new InMemoryDeliverySettlement(endpoint, delivery);
                    var transportMessage = CreateTransportMessage(delivery, settlement);

                    try
                    {
                        await boundedHandler(transportMessage, cancellationToken).ConfigureAwait(false);
                        await settlement.RequeueAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        await settlement.RequeueAsync(CancellationToken.None).ConfigureAwait(false);
                        throw;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Expected during consumer shutdown.
        }
        finally
        {
            SignalStopped();
        }
    }

    private static TransportMessage CreateTransportMessage(
        InMemoryPendingDelivery delivery,
        InMemoryDeliverySettlement settlement)
    {
        return new TransportMessage
        {
            MessagingSystem = TransportMessagingSystems.LiteBusInMemory,
            Body = delivery.Body,
            Headers = delivery.Headers,
            Destination = delivery.Destination,
            Route = delivery.Route,
            MessageId = delivery.MessageId,
            CorrelationId = delivery.CorrelationId,
            Redelivered = delivery.Redelivered,
            AckAsync = settlement.ReleaseAsync,
            NackAsync = settlement.RejectAsync
        };
    }

    private static TaskCompletionSource CreateStoppedTaskSource()
    {
        return new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private void SignalStopped()
    {
        _stoppedTcs.TrySetResult();
    }
}
