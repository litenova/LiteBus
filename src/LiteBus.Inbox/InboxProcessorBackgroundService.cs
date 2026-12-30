using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Processing;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Inbox;

/// <summary>
///     Runs the inbox processor in a continuous loop as LiteBus background service work.
/// </summary>
public sealed class InboxProcessorBackgroundService : IBackgroundService
{
    private readonly ProcessorBackgroundService<IInboxProcessor> _loop;

    /// <summary>
    ///     Creates a background service that runs the inbox processor loop.
    /// </summary>
    /// <param name="processor">Inbox processor that performs each pass.</param>
    /// <param name="processorOptions">Batch and lease options used to interpret adaptive polling.</param>
    /// <param name="hostOptions">Loop timing and adaptive polling options.</param>
    /// <param name="workSignal">Signal used to wait for work notifications or polling delays.</param>
    /// <param name="control">Control surface used to pause, resume, and drain the processor loop.</param>
    /// <param name="logger">Optional logger for processor loop diagnostics.</param>
    /// <param name="timeProvider">
    ///     The optional clock for the startup delay; <see cref="TimeProvider.System" /> when none is registered.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="processor" />, <paramref name="processorOptions" />, <paramref name="hostOptions" />,
    ///     <paramref name="workSignal" />, or <paramref name="control" /> is <see langword="null" />.
    /// </exception>
    public InboxProcessorBackgroundService(
        IInboxProcessor processor,
        InboxProcessorOptions processorOptions,
        InboxProcessorHostOptions hostOptions,
        IInboxWorkSignal workSignal,
        InboxProcessorControl control,
        ILogger<InboxProcessorBackgroundService>? logger = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(processorOptions);
        ArgumentNullException.ThrowIfNull(hostOptions);
        ArgumentNullException.ThrowIfNull(workSignal);
        ArgumentNullException.ThrowIfNull(control);

        var resolvedLogger = logger ?? NullLogger<InboxProcessorBackgroundService>.Instance;

        _loop = new ProcessorBackgroundService<IInboxProcessor>(
            processor,
            processorOptions,
            hostOptions,
            workSignal,
            control,
            InboxProcessorTelemetry.RecordLoopError,
            InboxProcessorLogMessages.LoopFailed,
            resolvedLogger,
            timeProvider);
    }

    /// <inheritdoc />
    public Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return _loop.ExecuteAsync(stoppingToken);
    }
}
