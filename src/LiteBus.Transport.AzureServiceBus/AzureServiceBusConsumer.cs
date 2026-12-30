using System;
using System.Threading;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using LiteBus.Transport.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Transport.AzureServiceBus;

/// <summary>
///     Consumes Azure Service Bus deliveries with manual completion and restart with backoff after processor errors.
/// </summary>
public sealed class AzureServiceBusConsumer : IMessageConsumer
{
    private readonly ServiceBusClient _client;

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    private int _disposed;

    private readonly AzureServiceBusTransportOptions _options;

    private readonly ILogger<AzureServiceBusConsumer> _logger;

    private static readonly Action<ILogger, Exception> ProcessorSessionRestartMessage =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(4001, "ProcessorSessionRestarting"),
            "Azure Service Bus consumer processor session failed and will restart with backoff.");

    private static readonly Action<ILogger, string?, ServiceBusFailureReason, Exception?> ServiceBusProcessorRestartMessage =
        LoggerMessage.Define<string?, ServiceBusFailureReason>(
            LogLevel.Warning,
            new EventId(4002, "ServiceBusProcessorSessionRestarting"),
            "Azure Service Bus consumer processor session failed for entity {EntityPath} with reason {Reason} and will restart with backoff.");

    private static readonly Action<ILogger, string?, ServiceBusFailureReason, Exception?> ServiceBusProcessorTerminalMessage =
        LoggerMessage.Define<string?, ServiceBusFailureReason>(
            LogLevel.Error,
            new EventId(4003, "ServiceBusProcessorSessionFailed"),
            "Azure Service Bus consumer processor session failed terminally for entity {EntityPath} with reason {Reason}.");

    private static readonly Action<ILogger, Exception> ProcessorDisposedMessage =
        LoggerMessage.Define(
            LogLevel.Error,
            new EventId(4004, "ServiceBusProcessorDisposed"),
            "Azure Service Bus consumer processor ended because the Service Bus client was disposed while the consumer was running.");

    private CancellationTokenSource? _consumeCts;

    private Task? _consumeTask;

    private TaskCompletionSource _stoppedTcs = CreateStoppedTaskSource();

    /// <summary>
    ///     Creates a Service Bus consumer from the shared client, transport options, and optional logger.
    /// </summary>
    /// <param name="client">Shared Service Bus client used to create processors.</param>
    /// <param name="options">Transport options controlling reconnect backoff.</param>
    /// <param name="logger">
    ///     Logger for processor recovery diagnostics, or <see langword="null" /> to discard recovery diagnostics.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="client" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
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
    ///     A faulted recovery loop is captured into the stop signal and surfaces through
    ///     <see cref="WaitUntilStoppedAsync" /> instead of being thrown here. When the caller cancels the stop wait
    ///     while the loop is still running, the loop handles are kept so a later <see cref="StopAsync" /> call can
    ///     finish the drain.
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
    ///     When the recovery loop is still running after the stop wait, disposal is deferred and a later call retries
    ///     the stop and cleanup.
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
    ///     A transient <see cref="ServiceBusException" /> is logged with its reason and entity path, and the session
    ///     restarts with exponential backoff. A non-transient <see cref="ServiceBusException" /> is logged as terminal
    ///     and faults the loop. An <see cref="ObjectDisposedException" /> during cancellation is a clean stop. The
    ///     same exception without cancellation faults the loop. Unexpected processor failures are logged and restart
    ///     the session with backoff.
    /// </remarks>
    /// <param name="options">Consumer options for the active subscription.</param>
    /// <param name="handler">Handler invoked for each delivery.</param>
    /// <param name="cancellationToken">Cancels the recovery loop.</param>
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
}
