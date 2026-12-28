using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Logging;

namespace LiteBus.Messaging.Processing;

/// <summary>
///     Runs a durable message processor in a continuous loop as LiteBus background service work.
/// </summary>
/// <typeparam name="TProcessor">The processor type that performs each pass.</typeparam>
internal sealed class ProcessorBackgroundService<TProcessor> : IBackgroundService
    where TProcessor : class, IMessageProcessor
{
    private readonly IProcessorBackgroundControl _control;

    private readonly ProcessorHostOptions _hostOptions;

    private readonly ILogger _logger;

    private readonly Action<ILogger, Exception> _logLoopFailed;

    private readonly TProcessor _processor;

    private readonly ProcessorOptions _processorOptions;

    private readonly Action _recordLoopError;

    private readonly IProcessorWorkSignal _workSignal;

    private readonly TimeProvider _timeProvider;

    public ProcessorBackgroundService(
        TProcessor processor,
        ProcessorOptions processorOptions,
        ProcessorHostOptions hostOptions,
        IProcessorWorkSignal workSignal,
        IProcessorBackgroundControl control,
        Action recordLoopError,
        Action<ILogger, Exception> logLoopFailed,
        ILogger logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(processorOptions);
        ArgumentNullException.ThrowIfNull(hostOptions);
        ArgumentNullException.ThrowIfNull(workSignal);
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(recordLoopError);
        ArgumentNullException.ThrowIfNull(logLoopFailed);
        ArgumentNullException.ThrowIfNull(logger);
        _processor = processor;
        _processorOptions = processorOptions;
        _hostOptions = hostOptions;
        _workSignal = workSignal;
        _control = control;
        _recordLoopError = recordLoopError;
        _logLoopFailed = logLoopFailed;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _hostOptions.Validate();

        if (!_hostOptions.Enabled)
        {
            return;
        }

        if (_hostOptions.StartupDelay > TimeSpan.Zero)
        {
            using var startupCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                stoppingToken,
                _control.DrainRequestedToken);

            try
            {
                await Task.Delay(_hostOptions.StartupDelay, _timeProvider, startupCancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_control.IsDraining && !stoppingToken.IsCancellationRequested)
            {
                // Drain bypasses startup delay so the loop can run its final pass immediately.
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await _control.WaitIfPausedAsync(stoppingToken).ConfigureAwait(false);
            var drainPass = _control.IsDraining;
            ProcessorPassResult? passResult = null;

            try
            {
                passResult = await _processor.ProcessPendingAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (stoppingToken.IsCancellationRequested)
            {
                if (drainPass)
                {
                    _control.SignalDrainComplete(exception);
                }

                return;
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception exception)
            {
                // Background processor loops must survive transient store or dispatch failures and continue polling.
                _recordLoopError();
                _logLoopFailed(_logger, exception);

                if (drainPass)
                {
                    _control.SignalDrainComplete(exception);
                    throw;
                }
            }
#pragma warning restore CA1031
            finally
            {
                _control.SignalPassComplete();
            }

            if (drainPass)
            {
                _control.SignalDrainComplete(null);
                return;
            }

            if (passResult is null || ShouldDelayAfterPass(passResult))
            {
                try
                {
                    await WaitForWorkOrDrainAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
#pragma warning disable CA1031 // The polling boundary must keep the processor alive when a work signal fails.
                catch (Exception exception)
                {
                    _recordLoopError();
                    _logLoopFailed(_logger, exception);
                }
#pragma warning restore CA1031
            }
        }
    }

    private async Task WaitForWorkOrDrainAsync(CancellationToken stoppingToken)
    {
        using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            stoppingToken,
            _control.DrainRequestedToken);

        try
        {
            await _workSignal
                .WaitForWorkOrDelayAsync(_hostOptions.PollInterval, waitCancellation.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_control.IsDraining && !stoppingToken.IsCancellationRequested)
        {
            // Drain cancellation only wakes the loop so it can enter its final pass without waiting for the poll interval.
        }
    }

    private bool ShouldDelayAfterPass(ProcessorPassResult passResult)
    {
        if (_hostOptions.PollInterval <= TimeSpan.Zero)
        {
            return false;
        }

        if (_hostOptions.UseAdaptivePolling && passResult.LeasedCount >= _processorOptions.BatchSize)
        {
            return false;
        }

        return true;
    }
}
