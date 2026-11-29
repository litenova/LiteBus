using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions.Processing;

namespace LiteBus.Storage.Sqlite.Stores;

/// <summary>
///     Coordinates in-process wakeup notifications for SQLite durable processors with a polling fallback delay.
/// </summary>
public sealed class SqliteWorkSignal : IProcessorWorkSignal, IAsyncDisposable, IDisposable
{
    /// <summary>
    ///     Signals that work arrived inside the current process or shutdown was requested.
    /// </summary>
    private readonly SemaphoreSlim _signal = new(0, int.MaxValue);

    /// <summary>
    ///     Tracks whether this signal has been disposed.
    /// </summary>
    private volatile bool _disposed;

    /// <summary>
    ///     Signals any processor waiting in <see cref="WaitForWorkOrDelayAsync" /> that new work was committed.
    /// </summary>
    public void Signal()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _signal.Release();
        }
        catch (ObjectDisposedException)
        {
            // Shutdown raced with a commit notification.
        }
        catch (SemaphoreFullException)
        {
            // Signal queue already holds pending wakeups.
        }
    }

    /// <inheritdoc />
    public async Task WaitForWorkOrDelayAsync(TimeSpan pollInterval, CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            await Task.Delay(pollInterval > TimeSpan.Zero ? pollInterval : Timeout.InfiniteTimeSpan, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (pollInterval <= TimeSpan.Zero)
        {
            await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        await _signal.WaitAsync(pollInterval, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _signal.Release();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (SemaphoreFullException)
        {
        }
    }
}
