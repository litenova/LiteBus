using System;
using System.Threading;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using LiteBus.Transport.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Transport.AzureServiceBus;

/// <summary>
///     Consumes Azure Service Bus deliveries with manual completion support and structured recovery on processor errors.
/// </summary>
public sealed class AzureServiceBusConsumer : IMessageConsumer
{
    /// <summary>
    ///     Gets the shared Service Bus client used to create processors.
    /// </summary>
    private readonly ServiceBusClient _client;

    /// <summary>
    ///     Serializes start and stop operations on the processor.
    /// </summary>
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    /// <summary>
    ///     Tracks whether asynchronous disposal has started.
    /// </summary>
    private int _disposed;

    /// <summary>
    ///     Gets the transport options controlling reconnect backoff.
    /// </summary>
    private readonly AzureServiceBusTransportOptions _options;

    /// <summary>
    ///     Gets the logger used for processor recovery diagnostics.
    /// </summary>
    private readonly ILogger<AzureServiceBusConsumer> _logger;

    /// <summary>
    ///     The delegate that writes the processor session restart event.
    /// </summary>
    private static readonly Action<ILogger, Exception> ProcessorSessionRestartMessage =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(4001, "ProcessorSessionRestarting"),
            "Azure Service Bus consumer processor session failed and will restart with backoff.");

    /// <summary>
    ///     The delegate that writes the transient Service Bus failure restart event.
    /// </summary>
    private static readonly Action<ILogger, string?, ServiceBusFailureReason, Exception?> ServiceBusProcessorRestartMessage =
        LoggerMessage.Define<string?, ServiceBusFailureReason>(
            LogLevel.Warning,
            new EventId(4002, "ServiceBusProcessorSessionRestarting"),
            "Azure Service Bus consumer processor session failed for entity {EntityPath} with reason {Reason} and will restart with backoff.");

    /// <summary>
    ///     The delegate that writes the terminal Service Bus failure event.
    /// </summary>
    private static readonly Action<ILogger, string?, ServiceBusFailureReason, Exception?> ServiceBusProcessorTerminalMessage =
        LoggerMessage.Define<string?, ServiceBusFailureReason>(
            LogLevel.Error,
            new EventId(4003, "ServiceBusProcessorSessionFailed"),
            "Azure Service Bus consumer processor session failed terminally for entity {EntityPath} with reason {Reason}.");

    /// <summary>
    ///     The delegate that writes the disposed client terminal event.
    /// </summary>
    private static readonly Action<ILogger, Exception> ProcessorDisposedMessage =
        LoggerMessage.Define(
            LogLevel.Error,
            new EventId(4004, "ServiceBusProcessorDisposed"),
            "Azure Service Bus consumer processor ended because the Service Bus client was disposed while the consumer was running.");

    /// <summary>
    ///     Gets the cancellation source used to stop the active recovery loop.
    /// </summary>
    private CancellationTokenSource? _consumeCts;

    /// <summary>
    ///     Gets the background task running the processor recovery loop.
    /// </summary>
    private Task? _consumeTask;

    /// <summary>
    ///     Signals when the active processor stops because of shutdown or failure.
    /// </summary>
    private TaskCompletionSource _stoppedTcs = CreateStoppedTaskSource();

    /// <summary>
    ///     Initializes a new instance of the <see cref="AzureServiceBusConsumer" /> class.
    /// </summary>
    /// <param name="client">The shared Service Bus client used to create processors.</param>
    /// <param name="options">The transport options controlling reconnect backoff.</param>
    /// <param name="logger">The optional logger for processor recovery diagnostics.</param>
    public AzureServiceBusConsumer(
        ServiceBusClient client,
        AzureServiceBusTransportOptions options,
        ILogger<AzureServiceBusConsumer>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _logger = logger ?? NullLogger<AzureServiceBusConsumer>.Instance;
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
        ArgumentOutOfRangeException.ThrowIfNegative(options.PrefetchCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxInFlightMessages, 1);

        if (options.MaxConcurrentCalls is { } maxConcurrentCalls)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrentCalls, 1);
        }

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (_consumeTask is not null)
            {
                throw new InvalidOperationException("The Azure Service Bus consumer is already started.");
            }

            _stoppedTcs = CreateStoppedTaskSource();
            _consumeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _consumeTask = RunWithRecoveryAsync(options, handler, _consumeCts.Token);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    ///     A faulted recovery loop is captured into the stop signal instead of thrown here, so the terminal failure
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
                    // Expected when cancellation stops the recovery loop.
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
    ///     When the recovery loop is still running after the stop wait, the lifecycle gate stays alive instead of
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
    ///     Runs the Service Bus processor until cancellation, restarting with exponential backoff after recoverable errors.
    /// </summary>
    /// <remarks>
    ///     <see cref="ServiceBusException" /> and <see cref="ObjectDisposedException" /> are handled explicitly before
    ///     the final <see cref="Exception" /> handler, which logs unexpected processor failures and retries with
    ///     exponential backoff because SDK-specific fault types cannot enumerate every recoverable session failure.
    ///     A transient <see cref="ServiceBusException" /> is logged with its reason and entity path and the session
    ///     restarts with backoff. A non-transient <see cref="ServiceBusException" /> is logged as a terminal failure
    ///     and faults the loop instead of restarting forever. An <see cref="ObjectDisposedException" /> raised while
    ///     shutdown is cancelling the loop is a clean stop; the same exception without cancellation means the client
    ///     was disposed underneath the running consumer and faults the loop.
    /// </remarks>
    /// <param name="options">The consumer options for the active subscription.</param>
    /// <param name="handler">The handler invoked for each delivery.</param>
    /// <param name="cancellationToken">The token used to cancel the recovery loop.</param>
    /// <returns>A task that completes when the recovery loop stops.</returns>
    private async Task RunWithRecoveryAsync(
        TransportConsumerOptions options,
        Func<TransportMessage, CancellationToken, Task> handler,
        CancellationToken cancellationToken)
    {
        var retryDelay = _options.ConsumerErrorRetryInterval;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await RunProcessorSessionAsync(options, handler, cancellationToken).ConfigureAwait(false);
                    retryDelay = _options.ConsumerErrorRetryInterval;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (ServiceBusException exception)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    if (!exception.IsTransient)
                    {
                        ServiceBusProcessorTerminalMessage(_logger, exception.EntityPath, exception.Reason, exception);
                        SignalStopped(exception);
                        throw;
                    }

                    ServiceBusProcessorRestartMessage(_logger, exception.EntityPath, exception.Reason, exception);

                    await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);

                    retryDelay = TimeSpan.FromMilliseconds(
                        Math.Min(retryDelay.TotalMilliseconds * 2, _options.ConsumerErrorRetryMaxInterval.TotalMilliseconds));
                }
                catch (ObjectDisposedException exception)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    ProcessorDisposedMessage(_logger, exception);
                    SignalStopped(exception);
                    throw;
                }
#pragma warning disable CA1031 // Last-resort recovery boundary: unexpected processor failures restart the session with backoff.
                catch (Exception exception)
                {
                    ProcessorSessionRestartMessage(_logger, exception);

                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);

                    retryDelay = TimeSpan.FromMilliseconds(
                        Math.Min(retryDelay.TotalMilliseconds * 2, _options.ConsumerErrorRetryMaxInterval.TotalMilliseconds));
                }
#pragma warning restore CA1031
            }
        }
        finally
        {
            SignalStopped();
        }
    }

    /// <summary>
    ///     Starts one processor session and waits until it stops because of an error or cancellation.
    /// </summary>
    /// <param name="options">The consumer options for the active subscription.</param>
    /// <param name="handler">The handler invoked for each delivery.</param>
    /// <param name="cancellationToken">The token used to cancel the session.</param>
    /// <returns>A task that completes when the processor session ends.</returns>
    private async Task RunProcessorSessionAsync(
        TransportConsumerOptions options,
        Func<TransportMessage, CancellationToken, Task> handler,
        CancellationToken cancellationToken)
    {
        var sessionStopped = CreateStoppedTaskSource();
        var sessionError = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var boundedHandler = TransportConsumerHandlerInvoker.CreateBoundedHandler(
            handler,
            options.MaxInFlightMessages);

        var processorOptions = new ServiceBusProcessorOptions
        {
            AutoCompleteMessages = false,
            PrefetchCount = options.PrefetchCount,
            ReceiveMode = ServiceBusReceiveMode.PeekLock
        };

        if (options.MaxConcurrentCalls is { } configuredMaxConcurrentCalls)
        {
            processorOptions.MaxConcurrentCalls = configuredMaxConcurrentCalls;
        }

        var processor = string.IsNullOrWhiteSpace(options.SubscriptionName)
            ? _client.CreateProcessor(options.Destination, processorOptions)
            : _client.CreateProcessor(options.Destination, options.SubscriptionName, processorOptions);

        try
        {
            processor.ProcessMessageAsync += async args =>
            {
                var ackHandlers = new TransportConsumerAckHandlers
                {
                    AckAsync = token => args.CompleteMessageAsync(args.Message, token),
                    NackAsync = (requeue, token) => requeue
                        ? args.AbandonMessageAsync(args.Message, cancellationToken: token)
                        : args.DeadLetterMessageAsync(args.Message, cancellationToken: token)
                };

                var transportMessage = AzureServiceBusMessageMapper.ToTransportMessage(
                    args.Message,
                    options.Destination,
                    ackHandlers);

                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    args.CancellationToken);

                await boundedHandler(transportMessage, linkedCts.Token)
                    .ConfigureAwait(false);
            };

            processor.ProcessErrorAsync += args =>
            {
                sessionError.TrySetResult(args.Exception);
                sessionStopped.TrySetResult();
                return Task.CompletedTask;
            };

            await processor.StartProcessingAsync(cancellationToken).ConfigureAwait(false);
            await sessionStopped.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

            if (sessionError.Task.IsCompletedSuccessfully && sessionError.Task.Result is { } exception)
            {
                throw exception;
            }

            await processor.StopProcessingAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            await processor.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Creates a new task source used to observe processor shutdown.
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
