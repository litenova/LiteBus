using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite.Stores;

namespace LiteBus.Storage.UnitTests.Sqlite;

/// <summary>
///     Verifies in-process work signaling, polling fallback, cancellation, and disposal.
/// </summary>
public sealed class SqliteWorkSignalTests
{
    /// <summary>
    ///     Verifies that a signal wakes a waiter before the polling interval elapses.
    /// </summary>
    /// <returns>A task that completes when the waiter has been released.</returns>
    [Fact]
    public async Task Signal_wakes_a_waiter_before_the_poll_interval()
    {
        var signal = new SqliteWorkSignal();

        try
        {
            var wait = signal.WaitForWorkOrDelayAsync(TimeSpan.FromSeconds(30));

            signal.Signal();

            await AwaitWithinAsync(wait).ConfigureAwait(false);
        }
        finally
        {
            signal.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that a signal raised before waiting is observed by the next wait.
    /// </summary>
    /// <returns>A task that completes when the waiter has been released.</returns>
    [Fact]
    public async Task Signal_raised_before_waiting_is_observed()
    {
        var signal = new SqliteWorkSignal();

        try
        {
            signal.Signal();

            await AwaitWithinAsync(signal.WaitForWorkOrDelayAsync(TimeSpan.FromSeconds(30)))
                .ConfigureAwait(false);
        }
        finally
        {
            signal.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that a zero polling interval waits for a signal rather than returning immediately.
    /// </summary>
    /// <returns>A task that completes when the waiter has been released.</returns>
    [Fact]
    public async Task Zero_poll_interval_waits_until_signaled()
    {
        var signal = new SqliteWorkSignal();

        try
        {
            var wait = signal.WaitForWorkOrDelayAsync(TimeSpan.Zero);

            wait.IsCompleted.Should().BeFalse();

            signal.Signal();

            await AwaitWithinAsync(wait).ConfigureAwait(false);
        }
        finally
        {
            signal.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that waiting falls back to a delay when no signal arrives.
    /// </summary>
    /// <returns>A task that completes when the delay has elapsed.</returns>
    [Fact]
    public async Task Wait_falls_back_to_the_poll_interval_when_no_signal_arrives()
    {
        var signal = new SqliteWorkSignal();

        try
        {
            var stopwatch = Stopwatch.StartNew();

            await signal.WaitForWorkOrDelayAsync(TimeSpan.FromMilliseconds(80)).ConfigureAwait(false);

            stopwatch.Stop();
            stopwatch.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(40));
        }
        finally
        {
            signal.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that a cancelled token releases a waiter with cancellation.
    /// </summary>
    /// <returns>A task that completes when cancellation has been observed.</returns>
    [Fact]
    public async Task Wait_observes_cancellation()
    {
        var signal = new SqliteWorkSignal();

        try
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            var act = async () => await signal
                .WaitForWorkOrDelayAsync(TimeSpan.FromSeconds(30), cancellation.Token)
                .ConfigureAwait(false);

            await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        }
        finally
        {
            signal.Dispose();
        }
    }

    /// <summary>
    ///     Verifies that synchronous disposal is idempotent and later signals are ignored.
    /// </summary>
    [Fact]
    public void Dispose_is_idempotent_and_signal_after_disposal_is_a_no_op()
    {
        var signal = new SqliteWorkSignal();

        signal.Dispose();
        signal.Dispose();

        var signalAfterDispose = () => signal.Signal();
        signalAfterDispose.Should().NotThrow();
    }

    /// <summary>
    ///     Verifies that asynchronous disposal is idempotent and waiting after disposal uses the delay fallback.
    /// </summary>
    /// <returns>A task that completes when both disposals and the fallback wait finish.</returns>
    [Fact]
    public async Task DisposeAsync_is_idempotent_and_waiting_after_disposal_falls_back_to_delay()
    {
        var signal = new SqliteWorkSignal();

        await signal.DisposeAsync().ConfigureAwait(false);
        await signal.DisposeAsync().ConfigureAwait(false);

        await signal.WaitForWorkOrDelayAsync(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
        var signalAfterDispose = () => signal.Signal();
        signalAfterDispose.Should().NotThrow();
    }

    /// <summary>
    ///     Waits for a task with a generous timeout so a missed signal fails instead of hanging.
    /// </summary>
    /// <param name="task">The task expected to complete after a signal.</param>
    /// <returns>A task that completes once <paramref name="task" /> finishes.</returns>
    private static async Task AwaitWithinAsync(Task task)
    {
        await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }
}
