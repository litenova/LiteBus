using Azure.Messaging.ServiceBus;
using LiteBus.Transport.Abstractions;
using LiteBus.Transport.AzureServiceBus;
using Microsoft.Extensions.Logging;

namespace LiteBus.Transport.UnitTests.AzureServiceBus;

/// <summary>
///     Verifies Azure Service Bus consumer recovery logging, terminal faults, and stop semantics.
/// </summary>
public sealed class AzureServiceBusConsumerTests
{
    /// <summary>
    ///     Verifies a transient Service Bus failure is logged with reason and entity and the session restarts.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task Start_WhenSessionFailsTransiently_ShouldLogReasonAndEntityAndRestart()
    {
        var secondSessionStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeServiceBusClient((session, cancellationToken) =>
        {
            if (session == 1)
            {
                return Task.FromException(new ServiceBusException(
                    "busy",
                    ServiceBusFailureReason.ServiceBusy,
                    "orders",
                    null));
            }

            secondSessionStarted.TrySetResult();
            return Task.CompletedTask;
        });
        var logger = new RecordingLogger();
        var consumer = new AzureServiceBusConsumer(client, CreateOptions(), logger);
        await using (consumer.ConfigureAwait(false))
        {
            await consumer.StartAsync(CreateConsumerOptions(), OnMessage).ConfigureAwait(false);
            await secondSessionStarted.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);

            logger.Entries.Should().ContainSingle();
            var restartEntry = logger.Entries[0];
            restartEntry.Level.Should().Be(LogLevel.Warning);
            restartEntry.Exception.Should().BeOfType<ServiceBusException>()
                .Which.Reason.Should().Be(ServiceBusFailureReason.ServiceBusy);
            restartEntry.Message.Should().Contain("ServiceBusy");
            restartEntry.Message.Should().Contain("orders");

            await consumer.StopAsync().ConfigureAwait(false);

            var wait = () => consumer.WaitUntilStoppedAsync();
            await wait.Should().NotThrowAsync().ConfigureAwait(false);
            client.SessionCount.Should().Be(2);
        }
    }

    /// <summary>
    ///     Verifies a non-transient Service Bus failure is logged as terminal and faults the wait handle once.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task Start_WhenSessionFailsNonTransiently_ShouldFaultWaitUntilStoppedAsyncWithoutRestarting()
    {
        var client = new FakeServiceBusClient((session, cancellationToken) => Task.FromException(
            new ServiceBusException(
                "missing",
                ServiceBusFailureReason.MessagingEntityNotFound,
                "orders",
                null)));
        var logger = new RecordingLogger();
        var consumer = new AzureServiceBusConsumer(client, CreateOptions(), logger);
        await using (consumer.ConfigureAwait(false))
        {
            await consumer.StartAsync(CreateConsumerOptions(), OnMessage).ConfigureAwait(false);

            var waitBeforeStop = () => consumer.WaitUntilStoppedAsync();
            await waitBeforeStop.Should().ThrowAsync<ServiceBusException>().ConfigureAwait(false);

            logger.Entries.Should().ContainSingle();
            var terminalEntry = logger.Entries[0];
            terminalEntry.Level.Should().Be(LogLevel.Error);
            terminalEntry.Exception.Should().BeOfType<ServiceBusException>()
                .Which.Reason.Should().Be(ServiceBusFailureReason.MessagingEntityNotFound);
            terminalEntry.Message.Should().Contain("MessagingEntityNotFound");
            terminalEntry.Message.Should().Contain("orders");
            client.SessionCount.Should().Be(1);

            var stop = () => consumer.StopAsync();
            await stop.Should().NotThrowAsync().ConfigureAwait(false);

            var waitAfterStop = () => consumer.WaitUntilStoppedAsync();
            await waitAfterStop.Should().ThrowAsync<ServiceBusException>().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies a disposed client underneath a running consumer is logged and faults the wait handle.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task Start_WhenClientDisposedUnderneathConsumer_ShouldFaultWaitUntilStoppedAsync()
    {
        var client = new FakeServiceBusClient(
            (session, cancellationToken) => Task.FromException(new ObjectDisposedException("client")));
        var logger = new RecordingLogger();
        var consumer = new AzureServiceBusConsumer(client, CreateOptions(), logger);
        await using (consumer.ConfigureAwait(false))
        {
            await consumer.StartAsync(CreateConsumerOptions(), OnMessage).ConfigureAwait(false);

            var waitBeforeStop = () => consumer.WaitUntilStoppedAsync();
            await waitBeforeStop.Should().ThrowAsync<ObjectDisposedException>().ConfigureAwait(false);

            logger.Entries.Should().ContainSingle();
            var disposedEntry = logger.Entries[0];
            disposedEntry.Level.Should().Be(LogLevel.Error);
            disposedEntry.Exception.Should().BeOfType<ObjectDisposedException>();
            disposedEntry.Message.Should().Contain("disposed");

            var stop = () => consumer.StopAsync();
            await stop.Should().NotThrowAsync().ConfigureAwait(false);

            var waitAfterStop = () => consumer.WaitUntilStoppedAsync();
            await waitAfterStop.Should().ThrowAsync<ObjectDisposedException>().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies cancelling the stop wait while a processor session ignores cancellation keeps the loop
    ///     handles, so a restart is refused and a later stop finishes the drain.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task StopAsync_WhenCallerCancelsWaitWhileSessionRuns_ShouldKeepHandlesUntilLaterStop()
    {
        var sessionEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSession = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeServiceBusClient(async (session, cancellationToken) =>
        {
            if (session == 1)
            {
                sessionEntered.TrySetResult();
                await releaseSession.Task.ConfigureAwait(false);
            }
        });
        var consumer = new AzureServiceBusConsumer(client, CreateOptions(), new RecordingLogger());
        await using (consumer.ConfigureAwait(false))
        {
            await consumer.StartAsync(CreateConsumerOptions(), OnMessage).ConfigureAwait(false);
            await sessionEntered.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);

            using var stopCts = new CancellationTokenSource();
            var stopTask = consumer.StopAsync(stopCts.Token);
            stopCts.Cancel();

            var stop = () => stopTask;
            await stop.Should().NotThrowAsync().ConfigureAwait(false);

            var restart = () => consumer.StartAsync(CreateConsumerOptions(), OnMessage);
            await restart.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

            releaseSession.TrySetResult();
            await consumer.StopAsync().ConfigureAwait(false);

            await consumer.StartAsync(CreateConsumerOptions(), OnMessage).ConfigureAwait(false);
            await consumer.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Creates fast retry options so recovery tests do not wait on production backoff values.
    /// </summary>
    /// <returns>The transport options for the fake client.</returns>
    private static AzureServiceBusTransportOptions CreateOptions()
    {
        return new AzureServiceBusTransportOptions
        {
            ConnectionString = "Endpoint=sb://example.servicebus.windows.net/;SharedAccessKeyName=test;SharedAccessKey=dGVzdGtleQ==",
            ConsumerErrorRetryInterval = TimeSpan.FromMilliseconds(10),
            ConsumerErrorRetryMaxInterval = TimeSpan.FromMilliseconds(100)
        };
    }

    /// <summary>
    ///     Creates consumer options targeting the fake queue.
    /// </summary>
    /// <returns>The consumer options for the fake queue.</returns>
    private static TransportConsumerOptions CreateConsumerOptions()
    {
        return new TransportConsumerOptions { Destination = "orders" };
    }

    /// <summary>
    ///     Completes handler invocations without settlement work.
    /// </summary>
    /// <param name="message">The delivered transport message.</param>
    /// <param name="cancellationToken">The handler cancellation token.</param>
    /// <returns>A completed task.</returns>
    private static Task OnMessage(TransportMessage message, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    ///     A Service Bus client stand-in returning scriptable processor sessions.
    /// </summary>
    private sealed class FakeServiceBusClient : ServiceBusClient
    {
        /// <summary>
        ///     Gets the scriptable start behavior invoked with the one-based session number.
        /// </summary>
        private readonly Func<int, CancellationToken, Task> _startBehavior;

        /// <summary>
        ///     Gets or sets the number of processor sessions created so far.
        /// </summary>
        private int _sessionCount;

        /// <summary>
        ///     Initializes a new instance of the <see cref="FakeServiceBusClient" /> class.
        /// </summary>
        /// <param name="startBehavior">The start behavior invoked for each processor session.</param>
        public FakeServiceBusClient(Func<int, CancellationToken, Task> startBehavior)
            : base("Endpoint=sb://example.servicebus.windows.net/;SharedAccessKeyName=test;SharedAccessKey=dGVzdGtleQ==")
        {
            _startBehavior = startBehavior;
        }

        /// <summary>
        ///     Gets the number of processor sessions created so far.
        /// </summary>
        public int SessionCount => _sessionCount;

        /// <summary>
        ///     Creates a fake processor for one queue session.
        /// </summary>
        /// <param name="queueName">The queue name.</param>
        /// <param name="options">The processor options.</param>
        /// <returns>The fake processor.</returns>
        public override ServiceBusProcessor CreateProcessor(string queueName, ServiceBusProcessorOptions options)
        {
            return new FakeServiceBusProcessor(_startBehavior, Interlocked.Increment(ref _sessionCount));
        }

        /// <summary>
        ///     Creates a fake processor for one subscription session.
        /// </summary>
        /// <param name="queueName">The topic name.</param>
        /// <param name="subscriptionName">The subscription name.</param>
        /// <param name="options">The processor options.</param>
        /// <returns>The fake processor.</returns>
        public override ServiceBusProcessor CreateProcessor(
            string queueName,
            string subscriptionName,
            ServiceBusProcessorOptions options)
        {
            return new FakeServiceBusProcessor(_startBehavior, Interlocked.Increment(ref _sessionCount));
        }
    }

    /// <summary>
    ///     A Service Bus processor stand-in with a scriptable start behavior.
    /// </summary>
    private sealed class FakeServiceBusProcessor : ServiceBusProcessor
    {
        /// <summary>
        ///     Gets the start behavior for this session.
        /// </summary>
        private readonly Func<int, CancellationToken, Task> _startBehavior;

        /// <summary>
        ///     Gets the one-based session number supplied to the start behavior.
        /// </summary>
        private readonly int _session;

        /// <summary>
        ///     Initializes a new instance of the <see cref="FakeServiceBusProcessor" /> class.
        /// </summary>
        /// <param name="startBehavior">The start behavior invoked when processing starts.</param>
        /// <param name="session">The one-based session number.</param>
        public FakeServiceBusProcessor(Func<int, CancellationToken, Task> startBehavior, int session)
        {
            _startBehavior = startBehavior;
            _session = session;
        }

        /// <summary>
        ///     Runs the scriptable start behavior for this session.
        /// </summary>
        /// <param name="cancellationToken">The token used to cancel processing.</param>
        /// <returns>A task that completes when the scripted start completes.</returns>
        public override Task StartProcessingAsync(CancellationToken cancellationToken)
        {
            return _startBehavior(_session, cancellationToken);
        }

        /// <summary>
        ///     Completes without stopping work because the fake owns no background delivery.
        /// </summary>
        /// <param name="cancellationToken">The token used to cancel processing.</param>
        /// <returns>A completed task.</returns>
        public override Task StopProcessingAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        /// <summary>
        ///     Completes without closing resources because the fake owns none. The sealed base dispose delegates here.
        /// </summary>
        /// <param name="cancellationToken">The token used to cancel closing.</param>
        /// <returns>A completed task.</returns>
        public override Task CloseAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     A logger stand-in recording formatted entries for assertions.
    /// </summary>
    private sealed class RecordingLogger : ILogger<AzureServiceBusConsumer>
    {
        /// <summary>
        ///     Gets the recorded log entries in call order.
        /// </summary>
        public List<LogEntry> Entries { get; } = [];

        /// <summary>
        ///     Records one formatted log entry.
        /// </summary>
        /// <typeparam name="TState">The log state type.</typeparam>
        /// <param name="logLevel">The entry severity.</param>
        /// <param name="eventId">The entry event identifier.</param>
        /// <param name="state">The entry state.</param>
        /// <param name="exception">The exception associated with the entry.</param>
        /// <param name="formatter">The formatter producing the entry message.</param>
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new LogEntry(logLevel, eventId, formatter(state, exception), exception));
        }

        /// <summary>
        ///     Returns whether logging is enabled for the level. Every level is enabled.
        /// </summary>
        /// <param name="logLevel">The entry severity to check.</param>
        /// <returns><see langword="true" /> for every level.</returns>
        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        /// <summary>
        ///     Starts a logging scope. The fake records no scope state.
        /// </summary>
        /// <typeparam name="TState">The scope state type.</typeparam>
        /// <param name="state">The scope state.</param>
        /// <returns><see langword="null" /> because no scope is tracked.</returns>
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }
    }

    /// <summary>
    ///     One recorded log entry.
    /// </summary>
    /// <param name="Level">The entry severity.</param>
    /// <param name="EventId">The entry event identifier.</param>
    /// <param name="Message">The formatted entry message.</param>
    /// <param name="Exception">The exception associated with the entry.</param>
    private sealed record LogEntry(LogLevel Level, EventId EventId, string Message, Exception? Exception);
}

