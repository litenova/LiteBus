namespace LiteBus.Outbox.UnitTests.Processing;

/// <summary>
///     Verifies completed pass counting and next-pass waiting on the outbox processor control.
/// </summary>
public sealed class OutboxProcessorControlPassNotificationTests
{
    /// <summary>
    ///     Verifies the completed pass count starts at zero and increments once per completed pass.
    /// </summary>
    [Fact]
    public async Task CompletedPassCount_should_increment_per_completed_pass()
    {
        var control = new OutboxProcessorControl();

        try
        {
            control.CompletedPassCount.Should().Be(0);

            await control.WaitIfPausedAsync(CancellationToken.None).ConfigureAwait(false);
            control.SignalPassComplete();
            control.CompletedPassCount.Should().Be(1);

            await control.WaitIfPausedAsync(CancellationToken.None).ConfigureAwait(false);
            control.SignalPassComplete();
            control.CompletedPassCount.Should().Be(2);
        }
        finally
        {
            await control.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies signalling without an active pass does not count as a completed pass.
    /// </summary>
    [Fact]
    public async Task SignalPassComplete_without_active_pass_should_not_increment()
    {
        var control = new OutboxProcessorControl();

        try
        {
            control.SignalPassComplete();

            control.CompletedPassCount.Should().Be(0);
        }
        finally
        {
            await control.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies a next-pass wait stays incomplete until a pass completes after the observed count.
    /// </summary>
    [Fact]
    public async Task WaitForNextPassAsync_should_complete_only_after_the_next_pass()
    {
        var control = new OutboxProcessorControl();

        try
        {
            var wait = control.WaitForNextPassAsync(control.CompletedPassCount);
            wait.IsCompleted.Should().BeFalse();

            await control.WaitIfPausedAsync(CancellationToken.None).ConfigureAwait(false);
            control.SignalPassComplete();

            await wait.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            control.CompletedPassCount.Should().Be(1);

            var settledWait = control.WaitForNextPassAsync(0);
            settledWait.IsCompleted.Should().BeTrue();
            await settledWait.ConfigureAwait(false);
        }
        finally
        {
            await control.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies cancelling a next-pass wait does not complete a pass or stop later waits.
    /// </summary>
    [Fact]
    public async Task WaitForNextPassAsync_when_cancelled_should_throw_without_completing_a_pass()
    {
        var control = new OutboxProcessorControl();

        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var act = () => control.WaitForNextPassAsync(0, cts.Token);

            await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
            control.CompletedPassCount.Should().Be(0);

            await control.WaitIfPausedAsync(CancellationToken.None).ConfigureAwait(false);
            control.SignalPassComplete();
            control.CompletedPassCount.Should().Be(1);
        }
        finally
        {
            await control.DisposeAsync().ConfigureAwait(false);
        }
    }
}
