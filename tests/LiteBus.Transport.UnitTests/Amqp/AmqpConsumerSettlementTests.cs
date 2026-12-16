using LiteBus.Transport.Abstractions;
using LiteBus.Transport.Amqp;

namespace LiteBus.Transport.UnitTests.Amqp;

/// <summary>
///     Verifies AMQP settlement is recorded only after the broker call succeeds and is never sent twice.
/// </summary>
public sealed class AmqpConsumerSettlementTests
{
    /// <summary>
    ///     Verifies a native handler that accepts and then throws does not trigger the failure-path requeue.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task NativeHandlerThatSettlesThenThrows_ShouldNotNackAgain()
    {
        var harness = new AmqpConsumerTestHarness();
        var consumer = new AmqpConsumer(harness);
        await using (consumer.ConfigureAwait(false))
        {
            var handlerRan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            await consumer.StartAsync(
                new AmqpConsumerOptions { QueueName = "orders" },
                async (message, token) =>
                {
                    await message.AcceptAsync(token).ConfigureAwait(false);
                    handlerRan.TrySetResult();
                    throw new InvalidOperationException("late failure");
                }).ConfigureAwait(false);

            await harness.DeliverAsync(42).ConfigureAwait(false);
            await handlerRan.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);

            harness.ActiveChannel!.AckCount.Should().Be(1);
            harness.ActiveChannel.NackCount.Should().Be(0);

            await consumer.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies a neutral handler that accepts and then throws does not trigger the invoker requeue.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task NeutralHandlerThatSettlesThenThrows_ShouldNotReturnToQueueAgain()
    {
        var harness = new AmqpConsumerTestHarness();
        var consumer = new AmqpConsumer(harness);
        await using (consumer.ConfigureAwait(false))
        {
            IMessageConsumer neutral = consumer;
            var handlerRan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            await neutral.StartAsync(
                new TransportConsumerOptions { Destination = "orders" },
                async (message, token) =>
                {
                    await message.AcceptAsync(token).ConfigureAwait(false);
                    handlerRan.TrySetResult();
                    throw new InvalidOperationException("late failure");
                }).ConfigureAwait(false);

            await harness.DeliverAsync(42).ConfigureAwait(false);
            await handlerRan.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);

            harness.ActiveChannel!.AckCount.Should().Be(1);
            harness.ActiveChannel.NackCount.Should().Be(0);

            await consumer.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies a failed broker acknowledgement rolls settlement back so the handler retry can settle.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task AcceptAsync_WhenBrokerAckFailsOnce_ShouldAllowRetryToSettle()
    {
        var harness = new AmqpConsumerTestHarness();
        var consumer = new AmqpConsumer(harness);
        await using (consumer.ConfigureAwait(false))
        {
            await consumer.StartAsync(
                new AmqpConsumerOptions { QueueName = "orders" },
                async (message, token) =>
                {
                    try
                    {
                        await message.AcceptAsync(token).ConfigureAwait(false);
                    }
                    catch (InvalidOperationException)
                    {
                        await message.AcceptAsync(token).ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);

            harness.ActiveChannel!.FailAckTimes = 1;

            await harness.DeliverAsync(43).ConfigureAwait(false);
            await WaitForAsync(
                () => harness.ActiveChannel!.AckCount == 2,
                TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            harness.ActiveChannel.AckCount.Should().Be(2);
            harness.ActiveChannel.NackCount.Should().Be(0);

            await consumer.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies a failed broker acknowledgement leaves the delivery unsettled for the failure-path requeue.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task HandlerThrowsAfterBrokerAckFails_ShouldNackThroughSettlementGuard()
    {
        var harness = new AmqpConsumerTestHarness();
        var consumer = new AmqpConsumer(harness);
        await using (consumer.ConfigureAwait(false))
        {
            await consumer.StartAsync(
                new AmqpConsumerOptions { QueueName = "orders" },
                async (message, token) =>
                {
                    await message.AcceptAsync(token).ConfigureAwait(false);
                }).ConfigureAwait(false);

            harness.ActiveChannel!.FailAckTimes = 1;

            await harness.DeliverAsync(44).ConfigureAwait(false);
            await WaitForAsync(
                () => harness.ActiveChannel!.NackCount == 1,
                TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            harness.ActiveChannel.AckCount.Should().Be(1);
            harness.ActiveChannel.NackCount.Should().Be(1);

            await consumer.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies a failed broker negative acknowledgement rolls settlement back so the handler retry can settle.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task ReturnToQueueAsync_WhenBrokerNackFailsOnce_ShouldAllowRetryToSettle()
    {
        var harness = new AmqpConsumerTestHarness();
        var consumer = new AmqpConsumer(harness);
        await using (consumer.ConfigureAwait(false))
        {
            await consumer.StartAsync(
                new AmqpConsumerOptions { QueueName = "orders" },
                async (message, token) =>
                {
                    try
                    {
                        await message.ReturnToQueueAsync(token).ConfigureAwait(false);
                    }
                    catch (InvalidOperationException)
                    {
                        await message.ReturnToQueueAsync(token).ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);

            harness.ActiveChannel!.FailNackTimes = 1;

            await harness.DeliverAsync(45).ConfigureAwait(false);
            await WaitForAsync(
                () => harness.ActiveChannel!.NackCount == 2,
                TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            harness.ActiveChannel.AckCount.Should().Be(0);
            harness.ActiveChannel.NackCount.Should().Be(2);

            await consumer.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Waits until the supplied condition becomes true or the timeout elapses.
    /// </summary>
    /// <param name="condition">The condition polled until it returns <see langword="true" />.</param>
    /// <param name="timeout">The maximum time to wait.</param>
    /// <returns>A task that completes when the condition becomes true.</returns>
    private static async Task WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long) timeout.TotalMilliseconds;

        while (!condition() && Environment.TickCount64 < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
    }
}
