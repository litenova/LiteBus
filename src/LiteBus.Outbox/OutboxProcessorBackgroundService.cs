using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Outbox;

/// <summary>
///     Runs the outbox processor in a continuous loop as LiteBus background service work.
/// </summary>
public sealed class OutboxProcessorBackgroundService : IBackgroundService
{
    private readonly ProcessorBackgroundService<IOutboxProcessor> _loop;

    /// <summary>
    ///     Creates an <see cref="OutboxProcessorBackgroundService" /> from the supplied processor, processor
    ///     options, host options, work signal, and <paramref name="control" />.
    /// </summary>
    /// <param name="processor">Outbox processor that performs each pass.</param>
    /// <param name="processorOptions">Batch and lease options used to interpret adaptive polling.</param>
    /// <param name="hostOptions">Loop timing and adaptive polling options.</param>
    /// <param name="workSignal">Signal used to wait for work notifications or polling delays.</param>
    /// <param name="control">Control surface used to pause, resume, and drain the processor loop.</param>
    /// <param name="logger">Logger for processor loop diagnostics, or <see langword="null" /> to discard it.</param>
    /// <param name="timeProvider">
    ///     The optional clock for the startup delay; <see cref="TimeProvider.System" /> when none is registered.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="processor" />, <paramref name="processorOptions" />, <paramref name="hostOptions" />,
    ///     <paramref name="workSignal" />, or <paramref name="control" /> is <see langword="null" />.
    /// </exception>
    public OutboxProcessorBackgroundService(
        IOutboxProcessor processor,
        OutboxProcessorOptions processorOptions,
        OutboxProcessorHostOptions hostOptions,
        IOutboxWorkSignal workSignal,
        OutboxProcessorControl control,
        ILogger<OutboxProcessorBackgroundService>? logger = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(processorOptions);
        ArgumentNullException.ThrowIfNull(hostOptions);
        ArgumentNullException.ThrowIfNull(workSignal);
        ArgumentNullException.ThrowIfNull(control);

        var resolvedLogger = logger ?? NullLogger<OutboxProcessorBackgroundService>.Instance;

        _loop = new ProcessorBackgroundService<IOutboxProcessor>(
            processor,
            processorOptions,
            hostOptions,
            workSignal,
            control,
            OutboxProcessorTelemetry.RecordLoopError,
            OutboxProcessorLogMessages.LoopFailed,
            resolvedLogger,
            timeProvider);
    }

    /// <inheritdoc />
    public Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return _loop.ExecuteAsync(stoppingToken);
    }
}
