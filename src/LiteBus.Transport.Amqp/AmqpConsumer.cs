using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Transport.Abstractions;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace LiteBus.Transport.Amqp;

/// <summary>
///     Consumes AMQP deliveries from one queue with manual acknowledgement support.
/// </summary>
public sealed class AmqpConsumer : IAmqpConsumer, IMessageConsumer
{
    private readonly IAmqpConnectionManager _connectionManager;

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    private int _disposed;

    private IChannel? _consumerChannel;

    private string? _consumerTag;

    private string? _activeQueueName;

    private CancellationTokenSource? _consumeCts;

    private TaskCompletionSource _stoppedTcs = CreateStoppedTaskSource();

    /// <summary>
    ///     Initializes a new instance of the <see cref="AmqpConsumer" /> class.
    /// </summary>
    /// <param name="connectionManager">The connection manager used to open the consumer channel.</param>
    public AmqpConsumer(IAmqpConnectionManager connectionManager)
    {
        ArgumentNullException.ThrowIfNull(connectionManager);
        _connectionManager = connectionManager;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Consumer handler failures use a broad <see cref="Exception" /> handler because broker SDK faults cannot be
    ///     enumerated safely at the transport boundary. <see cref="AmqpConsumerAckPolicy.ShouldNack" /> filters graceful
    ///     shutdown so unacknowledged deliveries follow channel-close semantics. Startup broker calls use a second broad
    ///     handler that releases the partially initialized channel and completes the stop signal, so one failed start does
    ///     not poison later subscriptions.
    /// </remarks>
    public async Task StartAsync(
        AmqpConsumerOptions options,
        Func<AmqpReceivedMessage, CancellationToken, Task> handler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxInFlightMessages, 1);

        var boundedHandler = CreateBoundedHandler(handler, options.MaxInFlightMessages);

        await StartCoreAsync(options, boundedHandler, cancellationToken).ConfigureAwait(false);
    }

    private async Task StartCoreAsync(
        AmqpConsumerOptions options,
        Func<AmqpReceivedMessage, CancellationToken, Task> boundedHandler,
        CancellationToken cancellationToken)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (_consumerChannel is not null)
            {
                throw new InvalidOperationException("The AMQP consumer is already started.");
            }

            _stoppedTcs = CreateStoppedTaskSource();
            _consumeCts = new CancellationTokenSource();
            var consumeToken = _consumeCts.Token;
            _activeQueueName = options.QueueName;

            try
            {
                _consumerChannel = await _connectionManager.CreateChannelAsync(cancellationToken).ConfigureAwait(false);

                _consumerChannel.ChannelShutdownAsync += OnChannelShutdownAsync;

                if (options.DeclareQueue)
                {
                    await _consumerChannel
                        .QueueDeclareAsync(
                            options.QueueName,
                            options.DurableQueue,
                            false,
                            false,
                            CopyQueueArguments(options.QueueArguments),
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                await _consumerChannel
                    .BasicQosAsync(0, options.PrefetchCount, false, cancellationToken)
                    .ConfigureAwait(false);

                var consumer = new AsyncEventingBasicConsumer(_consumerChannel);

                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    if (_consumerChannel is null)
                    {
                        return;
                    }

                    var settlement = new AmqpDeliverySettlement();
                    AmqpReceivedMessage? message = null;

                    try
                    {
                        message = CreateReceivedMessage(_consumerChannel, delivery, settlement);
                        await boundedHandler(message, consumeToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (consumeToken.IsCancellationRequested)
                    {
                        // Graceful shutdown: do not nack so unacknowledged deliveries follow channel-close semantics.
                    }
#pragma warning disable CA1031 // Handler failures are intentionally broad; nack policy filters graceful shutdown.
                    catch (Exception exception) when (AmqpConsumerAckPolicy.ShouldNack(exception, consumeToken))
#pragma warning restore CA1031
                    {
                        if (settlement.IsSettled || message is null)
                        {
                            return;
                        }

                        if (_consumerChannel.IsOpen)
                        {
                            try
                            {
                                await message.NackDelegate(false, true, consumeToken).ConfigureAwait(false);
                            }
                            catch (AlreadyClosedException)
                            {
                                SignalStopped();
                            }
                        }
                    }
                };

                _consumerTag = await _consumerChannel
                    .BasicConsumeAsync(
                        options.QueueName,
                        false,
                        options.ConsumerTag ?? string.Empty,
                        false,
                        options.Exclusive,
                        null,
                        consumer,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Startup broker faults cannot be enumerated; cleanup prevents poisoned state.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                if (_consumerChannel is not null)
                {
                    _consumerChannel.ChannelShutdownAsync -= OnChannelShutdownAsync;
                    await _consumerChannel.DisposeAsync().ConfigureAwait(false);
                    _consumerChannel = null;
                }

                if (_consumeCts is not null)
                {
                    _consumeCts.Dispose();
                    _consumeCts = null;
                }

                _activeQueueName = null;
                _consumerTag = null;
                SignalStopped(exception);
                throw;
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Expected broker shutdown failures from the cancel call are swallowed so stopping always releases the
    ///     channel, clears subscription state, and signals stopped. Any other failure still runs the same cleanup
    ///     in a finally block before the exception escapes, so a failed stop never poisons a later start.
    /// </remarks>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (_consumerChannel is null)
            {
                SignalStopped();
                return;
            }

            var channel = _consumerChannel;
            var consumeCts = _consumeCts;
            var consumerTag = _consumerTag;
            _consumerChannel = null;
            _consumerTag = null;
            _activeQueueName = null;
            _consumeCts = null;

            try
            {
                if (consumeCts is not null)
                {
                    await consumeCts.CancelAsync().ConfigureAwait(false);
                }

                channel.ChannelShutdownAsync -= OnChannelShutdownAsync;

                if (!string.IsNullOrWhiteSpace(consumerTag) && channel.IsOpen)
                {
                    try
                    {
                        await channel.BasicCancelAsync(consumerTag, cancellationToken: cancellationToken).ConfigureAwait(false);
                    }
                    catch (AlreadyClosedException)
                    {
                        // The broker or caller already closed the shared connection.
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        // The stop caller cancelled the shutdown token; cleanup continues below.
                    }
                    catch (BrokerUnreachableException)
                    {
                        // The broker is unreachable; the channel disposal below releases local state.
                    }
                    catch (ObjectDisposedException)
                    {
                        // The channel was already disposed by a racing shutdown path.
                    }
                    catch (OperationInterruptedException)
                    {
                        // The broker interrupted the cancel because the channel is shutting down.
                    }
                }
            }
            finally
            {
                try
                {
                    await channel.DisposeAsync().ConfigureAwait(false);
                }
                finally
                {
                    consumeCts?.Dispose();
                    SignalStopped();
                }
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

    /// <inheritdoc />
    /// <remarks>
    ///     A <see cref="TransportConsumerOptions.PrefetchCount" /> of zero maps to RabbitMQ's unlimited native
    ///     prefetch window. Set an explicit bound when consuming from a large backlog with slow handlers.
    /// </remarks>
    public Task StartAsync(
        TransportConsumerOptions options,
        Func<TransportMessage, CancellationToken, Task> handler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Destination);
        ArgumentOutOfRangeException.ThrowIfNegative(options.PrefetchCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.PrefetchCount, ushort.MaxValue);

        var boundedHandler = CreateBoundedHandler<TransportMessage>(
            (message, token) => TransportConsumerHandlerInvoker.InvokeAsync(message, handler, token),
            options.MaxInFlightMessages);

        return StartCoreAsync(
            new AmqpConsumerOptions
            {
                QueueName = options.Destination,
                PrefetchCount = (ushort) options.PrefetchCount,
                MaxInFlightMessages = options.MaxInFlightMessages,
                DeclareQueue = options.DeclareDestination,
                DurableQueue = options.DurableDestination,
                Exclusive = options.Exclusive,
                ConsumerTag = options.ConsumerTag,
                QueueArguments = options.DestinationArguments
            },
            (message, token) =>
            {
                var transportMessage = ToTransportMessage(message);
                return boundedHandler(transportMessage, token);
            },
            cancellationToken);
    }

    /// <summary>
    ///     Creates a handler that limits concurrent delivery processing for one subscription.
    /// </summary>
    /// <typeparam name="TMessage">The delivery type passed to the handler.</typeparam>
    /// <param name="handler">The consumer handler to invoke.</param>
    /// <param name="maxInFlightMessages">The maximum number of handler invocations admitted concurrently.</param>
    /// <returns>A handler with subscription-scoped admission control.</returns>
    internal static Func<TMessage, CancellationToken, Task> CreateBoundedHandler<TMessage>(
        Func<TMessage, CancellationToken, Task> handler,
        int maxInFlightMessages)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxInFlightMessages, 1);

        var admission = new SemaphoreSlim(maxInFlightMessages, maxInFlightMessages);

        return async (message, cancellationToken) =>
        {
            await admission.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                await handler(message, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                admission.Release();
            }
        };
    }

    private TransportMessage ToTransportMessage(AmqpReceivedMessage message)
    {
        return new TransportMessage
        {
            MessagingSystem = TransportMessagingSystems.RabbitMq,
            Body = message.Body,
            Headers = message.Headers,
            Destination = _activeQueueName ?? message.Exchange,
            Route = message.RoutingKey,
            MessageId = message.MessageId,
            CorrelationId = message.CorrelationId,
            Redelivered = message.Redelivered,
            AckAsync = message.AcceptAsync,
            NackAsync = (requeue, token) => message.NackDelegate(false, requeue, token)
        };
    }

    private static TaskCompletionSource CreateStoppedTaskSource()
    {
        return new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private void SignalStopped(Exception? exception = null)
    {
        if (exception is not null)
        {
            _stoppedTcs.TrySetException(exception);
            return;
        }

        _stoppedTcs.TrySetResult();
    }

    private Task OnChannelShutdownAsync(object? sender, ShutdownEventArgs args)
    {
        SignalStopped(args.Exception);
        return Task.CompletedTask;
    }

    private AmqpReceivedMessage CreateReceivedMessage(
        IChannel channel,
        BasicDeliverEventArgs delivery,
        AmqpDeliverySettlement settlement)
    {
        return new AmqpReceivedMessage
        {
            Body = delivery.Body.ToArray(),
            Headers = CopyHeaders(delivery.BasicProperties.Headers),
            DeliveryTag = delivery.DeliveryTag,
            Exchange = delivery.Exchange,
            RoutingKey = delivery.RoutingKey,
            QueueName = _activeQueueName,
            MessageId = delivery.BasicProperties.MessageId,
            CorrelationId = delivery.BasicProperties.CorrelationId,
            Redelivered = delivery.Redelivered,
            AckDelegate = async (multiple, token) =>
            {
                if (!settlement.TryBeginSettlement())
                {
                    return;
                }

                var completed = false;

                try
                {
                    await channel.BasicAckAsync(delivery.DeliveryTag, multiple, token).ConfigureAwait(false);
                    completed = true;
                }
                finally
                {
                    if (completed)
                    {
                        settlement.CompleteSettlement();
                    }
                    else
                    {
                        settlement.RollbackSettlement();
                    }
                }
            },
            NackDelegate = async (multiple, requeue, token) =>
            {
                if (!settlement.TryBeginSettlement())
                {
                    return;
                }

                var completed = false;

                try
                {
                    await channel.BasicNackAsync(delivery.DeliveryTag, multiple, requeue, token).ConfigureAwait(false);
                    completed = true;
                }
                finally
                {
                    if (completed)
                    {
                        settlement.CompleteSettlement();
                    }
                    else
                    {
                        settlement.RollbackSettlement();
                    }
                }
            }
        };
    }

    private static Dictionary<string, object?> CopyHeaders(IDictionary<string, object?>? headers)
    {
        if (headers is null || headers.Count == 0)
        {
            return new Dictionary<string, object?>(StringComparer.Ordinal);
        }

        return new Dictionary<string, object?>(headers, StringComparer.Ordinal);
    }

    private static Dictionary<string, object?>? CopyQueueArguments(IReadOnlyDictionary<string, object?>? arguments)
    {
        if (arguments is null || arguments.Count == 0)
        {
            return null;
        }

        return new Dictionary<string, object?>(arguments, StringComparer.Ordinal);
    }
}
