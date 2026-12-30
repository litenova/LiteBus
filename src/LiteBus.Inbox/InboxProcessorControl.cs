using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;

namespace LiteBus.Inbox;

/// <summary>
///     Gates the inbox processor background loop for pause, resume, and drain operations.
/// </summary>
public sealed class InboxProcessorControl : IInboxProcessorControl, IProcessorBackgroundControl, IAsyncDisposable
{
    private readonly TaskCompletionSource _drainComplete =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly CancellationTokenSource _drainRequested = new();

    private readonly object _sync = new();

    private TaskCompletionSource _passComplete = CreateCompletedSignal();

    private TaskCompletionSource _resume = CreateCompletedSignal();

    private volatile bool _drainSignalled;

    private bool _passActive;

    private volatile ProcessorState _state = ProcessorState.Running;

    /// <summary>
    ///     Gets a value indicating whether the loop should perform one final pass and exit.
    /// </summary>
    /// <value><see langword="true" /> when <see cref="DrainAsync" /> has been requested; otherwise <see langword="false" />.</value>
    internal bool IsDraining => _drainSignalled;

    /// <inheritdoc />
    CancellationToken IProcessorBackgroundControl.DrainRequestedToken => _drainRequested.Token;

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _drainRequested.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ProcessorState State => _state;

    /// <inheritdoc />
    public async Task PauseAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Task passComplete;

        lock (_sync)
        {
            ThrowIfDraining();

            if (_state == ProcessorState.Running)
            {
                _state = ProcessorState.Paused;
                _resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            passComplete = _passComplete.Task;
        }

        await passComplete.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task ResumeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            ThrowIfDraining();

            if (_state == ProcessorState.Paused)
            {
                _state = ProcessorState.Running;
                _resume.TrySetResult();
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task DrainAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (timeout != Timeout.InfiniteTimeSpan)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var signalDrain = false;

        lock (_sync)
        {
            if (!_drainSignalled)
            {
                _state = ProcessorState.Draining;
                _drainSignalled = true;
                signalDrain = true;
                _resume.TrySetResult();
            }
        }

        if (signalDrain)
        {
            await _drainRequested.CancelAsync().ConfigureAwait(false);
        }

        await _drainComplete.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    Task IProcessorBackgroundControl.WaitIfPausedAsync(CancellationToken cancellationToken)
    {
        return WaitIfPausedAsync(cancellationToken);
    }

    /// <inheritdoc />
    bool IProcessorBackgroundControl.IsDraining => IsDraining;

    /// <inheritdoc />
    void IProcessorBackgroundControl.SignalPassComplete()
    {
        SignalPassComplete();
    }

    /// <inheritdoc />
    void IProcessorBackgroundControl.SignalDrainComplete(Exception? exception)
    {
        SignalDrainComplete(exception);
    }

    /// <summary>
    ///     Waits until the processor loop may enter the next pass.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel waiting for the gate.</param>
    /// <returns>A task that completes when the loop may proceed.</returns>
    internal async Task WaitIfPausedAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task resume;

            lock (_sync)
            {
                if (_state != ProcessorState.Paused)
                {
                    if (_passActive)
                    {
                        throw new InvalidOperationException("The inbox processor loop attempted to start overlapping passes.");
                    }

                    _passActive = true;
                    _passComplete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    return;
                }

                resume = _resume.Task;
            }

            await resume.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Signals that the active processor pass has completed.
    /// </summary>
    internal void SignalPassComplete()
    {
        lock (_sync)
        {
            if (!_passActive)
            {
                return;
            }

            _passActive = false;
            _passComplete.TrySetResult();
        }
    }

    /// <summary>
    ///     Signals that the processor loop exited after completing or failing the drain pass.
    /// </summary>
    /// <param name="exception">The failure that ended the drain pass, or <see langword="null" /> when it succeeded.</param>
    internal void SignalDrainComplete(Exception? exception = null)
    {
        if (exception is null)
        {
            _drainComplete.TrySetResult();
            return;
        }

        _drainComplete.TrySetException(exception);
    }

    private void ThrowIfDraining()
    {
        if (_drainSignalled)
        {
            throw new InvalidOperationException("The inbox processor cannot pause or resume after drain has started.");
        }
    }

    private static TaskCompletionSource CreateCompletedSignal()
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        signal.SetResult();
        return signal;
    }
}
