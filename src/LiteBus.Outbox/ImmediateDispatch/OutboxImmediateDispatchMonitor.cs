using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Outbox.Abstractions;

namespace LiteBus.Outbox.ImmediateDispatch;

/// <summary>
///     Tracks background immediate dispatches so callers can wait until every tracked dispatch has finished.
/// </summary>
/// <remarks>
///     Registered as a singleton by the outbox module when immediate dispatch is enabled. The commit listener
///     tracks each background dispatch task it starts, and <see cref="WaitForInFlightAsync" /> completes when the
///     tracked count returns to zero. Cancelling the wait never cancels a tracked dispatch.
/// </remarks>
internal sealed class OutboxImmediateDispatchMonitor : IOutboxImmediateDispatchMonitor
{
    /// <summary>
    ///     Guards <see cref="_inFlightCount" /> and <see cref="_idleSignal" />.
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    ///     Gets the number of tracked background dispatches that have not finished yet.
    /// </summary>
    private int _inFlightCount;

    /// <summary>
    ///     Completes when the tracked count returns to zero; created again when a dispatch starts from idle.
    /// </summary>
    private TaskCompletionSource? _idleSignal;

    /// <inheritdoc />
    public int InFlightCount
    {
        get
        {
            lock (_gate)
            {
                return _inFlightCount;
            }
        }
    }

    /// <inheritdoc />
    public async Task WaitForInFlightAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task idleTask;

            lock (_gate)
            {
                if (_inFlightCount == 0)
                {
                    return;
                }

                idleTask = _idleSignal!.Task;
            }

            await idleTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Records one background dispatch as in flight until its task finishes.
    /// </summary>
    /// <param name="dispatchTask">The background dispatch task to track.</param>
    internal void Track(Task dispatchTask)
    {
        ArgumentNullException.ThrowIfNull(dispatchTask);

        lock (_gate)
        {
            if (_inFlightCount == 0)
            {
                _idleSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            _inFlightCount++;
        }

        _ = dispatchTask.ContinueWith(
            static (_, state) => ((OutboxImmediateDispatchMonitor) state!).CompleteOne(),
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    ///     Marks one tracked background dispatch as finished and wakes waiters when the last one finishes.
    /// </summary>
    private void CompleteOne()
    {
        TaskCompletionSource? signal = null;

        lock (_gate)
        {
            _inFlightCount--;

            if (_inFlightCount == 0)
            {
                signal = _idleSignal;
            }
        }

        signal?.TrySetResult();
    }
}
