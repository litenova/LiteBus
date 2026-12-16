using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.ImmediateDispatch;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Logging;

namespace LiteBus.Outbox.UnitTests.ImmediateDispatch;

/// <summary>
///     Verifies background immediate dispatch failures are logged through the logger resolved from the fresh dispatch scope.
/// </summary>
public sealed class ImmediateDispatchBackgroundLoggerTests
{
    /// <summary>
    ///     Verifies a background dispatch failure after the fresh scope resolves its logger is logged through that logger and not through the mediation logger.
    /// </summary>
    [Fact]
    public async Task Background_dispatch_failure_should_log_through_scope_resolved_logger()
    {
        var mediationLogger = new RecordingLogger();
        var scopeLogger = new RecordingLogger();
        var monitor = new OutboxImmediateDispatchMonitor();
        var tracker = new StagedImmediateEnvelopes();
        tracker.Add(Guid.NewGuid());

        var leaseFailure = new InvalidOperationException("Lease failure for the background dispatch logger probe.");
        var listener = new OutboxImmediateDispatchListener(
            tracker,
            new OutboxImmediateDispatchOptions { Mode = OutboxImmediateDispatchMode.Background },
            new OutboxProcessorOptions(),
            new ThrowingLeaseStore(leaseFailure),
            new NoOpStateWriter(),
            new NoOpDispatcher(),
            TimeProvider.System,
            new ScopeLoggerDispatchScopeFactory(scopeLogger),
            hooks: null,
            logger: mediationLogger,
            monitor: monitor);

        await listener.OnCommittedAsync(CancellationToken.None).ConfigureAwait(false);
        await monitor.WaitForInFlightAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var entry = scopeLogger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Warning);
        entry.EventId.Id.Should().Be(2012);
        entry.EventId.Name.Should().Be("BackgroundDispatchFailed");
        entry.Exception.Should().BeSameAs(leaseFailure);
        entry.Message.Should().Contain("background mode failed");
        mediationLogger.Entries.Should().BeEmpty();
    }

    /// <summary>
    ///     A recorded log entry.
    /// </summary>
    /// <param name="Level">The log level.</param>
    /// <param name="EventId">The event identifier.</param>
    /// <param name="Exception">The exception passed to the logger, or <see langword="null" /> when none was passed.</param>
    /// <param name="Message">The formatted message.</param>
    private sealed record LogEntry(LogLevel Level, EventId EventId, Exception? Exception, string Message);

    /// <summary>
    ///     A logger recording every entry it receives.
    /// </summary>
    private sealed class RecordingLogger : ILogger<OutboxImmediateDispatchListener>
    {
        /// <summary>
        ///     Guards the recorded entries, which a background dispatch writes from another thread.
        /// </summary>
        private readonly object _gate = new();

        /// <summary>
        ///     The recorded entries.
        /// </summary>
        private readonly List<LogEntry> _entries = [];

        /// <summary>
        ///     Gets a snapshot of the recorded entries.
        /// </summary>
        public IReadOnlyList<LogEntry> Entries
        {
            get
            {
                lock (_gate)
                {
                    return _entries.ToArray();
                }
            }
        }

        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return NullScope.Instance;
        }

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        /// <inheritdoc />
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);

            lock (_gate)
            {
                _entries.Add(new LogEntry(logLevel, eventId, exception, formatter(state, exception)));
            }
        }

        /// <summary>
        ///     A scope that does nothing when disposed.
        /// </summary>
        private sealed class NullScope : IDisposable
        {
            /// <summary>
            ///     Gets the shared do-nothing scope.
            /// </summary>
            public static NullScope Instance { get; } = new();

            /// <inheritdoc />
            public void Dispose()
            {
            }
        }
    }

    /// <summary>
    ///     A lease store failing every lease with a fixed exception.
    /// </summary>
    private sealed class ThrowingLeaseStore : IOutboxTargetedLeaseStore
    {
        /// <summary>
        ///     The exception every lease fails with.
        /// </summary>
        private readonly Exception _failure;

        /// <summary>
        ///     Initializes a new instance of the <see cref="ThrowingLeaseStore" /> class.
        /// </summary>
        /// <param name="failure">The exception every lease fails with.</param>
        public ThrowingLeaseStore(Exception failure)
        {
            ArgumentNullException.ThrowIfNull(failure);
            _failure = failure;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<OutboxEnvelope>> LeaseByIdAsync(
            OutboxTargetedLeaseRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            return Task.FromException<IReadOnlyList<OutboxEnvelope>>(_failure);
        }

        /// <inheritdoc />
        public Task<bool> ReleaseByIdAsync(
            OutboxTargetedReleaseRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            return Task.FromResult(false);
        }
    }

    /// <summary>
    ///     A state writer that writes nothing.
    /// </summary>
    private sealed class NoOpStateWriter : IOutboxStateWriter
    {
        /// <inheritdoc />
        public Task<PersistResult> PersistAsync(
            IReadOnlyList<OutboxEnvelope> envelopes,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(envelopes);
            return Task.FromResult(PersistResult.Empty);
        }
    }

    /// <summary>
    ///     A dispatcher that publishes nothing.
    /// </summary>
    private sealed class NoOpDispatcher : IOutboxDispatcher
    {
        /// <inheritdoc />
        public Task DispatchAsync(OutboxEnvelope message, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Creates dispatch scopes whose provider resolves only the supplied logger, so every other service falls back to the listener services.
    /// </summary>
    private sealed class ScopeLoggerDispatchScopeFactory : IMessageDispatchScopeFactory
    {
        /// <summary>
        ///     The logger every created scope resolves.
        /// </summary>
        private readonly ILogger<OutboxImmediateDispatchListener> _logger;

        /// <summary>
        ///     Initializes a new instance of the <see cref="ScopeLoggerDispatchScopeFactory" /> class.
        /// </summary>
        /// <param name="logger">The logger every created scope resolves.</param>
        public ScopeLoggerDispatchScopeFactory(ILogger<OutboxImmediateDispatchListener> logger)
        {
            ArgumentNullException.ThrowIfNull(logger);
            _logger = logger;
        }

        /// <inheritdoc />
        public IMessageDispatchScope CreateScope()
        {
            return new LoggerDispatchScope(_logger);
        }

        /// <summary>
        ///     A dispatch scope with a provider resolving only the supplied logger.
        /// </summary>
        private sealed class LoggerDispatchScope : IMessageDispatchScope
        {
            /// <summary>
            ///     Initializes a new instance of the <see cref="LoggerDispatchScope" /> class.
            /// </summary>
            /// <param name="logger">The logger the scoped provider resolves.</param>
            public LoggerDispatchScope(ILogger<OutboxImmediateDispatchListener> logger)
            {
                ArgumentNullException.ThrowIfNull(logger);
                ServiceProvider = new LoggerServiceProvider(logger);
            }

            /// <inheritdoc />
            public IServiceProvider ServiceProvider { get; }

            /// <inheritdoc />
            public void Dispose()
            {
            }

            /// <inheritdoc />
            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }

        /// <summary>
        ///     A service provider resolving only the supplied logger.
        /// </summary>
        private sealed class LoggerServiceProvider : IServiceProvider
        {
            /// <summary>
            ///     The logger resolved for the listener logger type.
            /// </summary>
            private readonly ILogger<OutboxImmediateDispatchListener> _logger;

            /// <summary>
            ///     Initializes a new instance of the <see cref="LoggerServiceProvider" /> class.
            /// </summary>
            /// <param name="logger">The logger resolved for the listener logger type.</param>
            public LoggerServiceProvider(ILogger<OutboxImmediateDispatchListener> logger)
            {
                ArgumentNullException.ThrowIfNull(logger);
                _logger = logger;
            }

            /// <inheritdoc />
            public object? GetService(Type serviceType)
            {
                return serviceType == typeof(ILogger<OutboxImmediateDispatchListener>) ? _logger : null;
            }
        }
    }
}
