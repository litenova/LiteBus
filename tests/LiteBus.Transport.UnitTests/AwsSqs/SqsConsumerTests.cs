using System.Net;
using System.Reflection;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using LiteBus.Transport.Abstractions;
using LiteBus.Transport.AwsSqs;

namespace LiteBus.Transport.UnitTests.AwsSqs;

/// <summary>
///     Verifies SQS consumer poison handling and stop semantics.
/// </summary>
public sealed class SqsConsumerTests
{
    /// <summary>
    ///     Verifies a message with an undecodable body is deleted as poison while the loop continues.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task PoisonBase64Body_ShouldDeletePoisonAndContinueLoop()
    {
        var client = DispatchProxy.Create<IAmazonSQS, FakeSqsProxy>();
        var fake = (FakeSqsProxy) (object) client;

        var poison = new Message
        {
            MessageId = "poison-1",
            Body = "!!!not-base64!!!",
            ReceiptHandle = "receipt-poison",
            MessageAttributes = new Dictionary<string, MessageAttributeValue>(StringComparer.Ordinal)
            {
                [TransportHeaders.ContentEncoding] = new MessageAttributeValue
                {
                    DataType = "String",
                    StringValue = "base64"
                }
            }
        };

        await RunPoisonScenarioAsync(fake, client, poison).ConfigureAwait(false);

        fake.DeletedReceipts.Should().Contain("receipt-poison");
    }

    /// <summary>
    ///     Verifies a message with malformed packed headers is deleted as poison while the loop continues.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task PoisonPackedHeaders_ShouldDeletePoisonAndContinueLoop()
    {
        var client = DispatchProxy.Create<IAmazonSQS, FakeSqsProxy>();
        var fake = (FakeSqsProxy) (object) client;

        var poison = new Message
        {
            MessageId = "poison-2",
            Body = """{"ok":true}""",
            ReceiptHandle = "receipt-poison-headers",
            MessageAttributes = new Dictionary<string, MessageAttributeValue>(StringComparer.Ordinal)
            {
                ["litebus-headers"] = new MessageAttributeValue
                {
                    DataType = "String",
                    StringValue = "{not-json"
                }
            }
        };

        await RunPoisonScenarioAsync(fake, client, poison).ConfigureAwait(false);

        fake.DeletedReceipts.Should().Contain("receipt-poison-headers");
    }

    /// <summary>
    ///     Verifies a non-shutdown <see cref="TaskCanceledException" /> during poison deletion is treated as
    ///     best-effort and does not fault the consume loop.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task PoisonMessage_WhenDeleteTimesOutWithoutShutdown_ShouldContinueLoop()
    {
        var client = DispatchProxy.Create<IAmazonSQS, FakeSqsProxy>();
        var fake = (FakeSqsProxy) (object) client;

        var poison = new Message
        {
            MessageId = "poison-timeout",
            Body = "!!!not-base64!!!",
            ReceiptHandle = "receipt-poison-timeout",
            MessageAttributes = new Dictionary<string, MessageAttributeValue>(StringComparer.Ordinal)
            {
                [TransportHeaders.ContentEncoding] = new MessageAttributeValue
                {
                    DataType = "String",
                    StringValue = "base64"
                }
            }
        };

        var poisonDeleteAttempts = 0;
        fake.DeleteFunc = (request, _) =>
        {
            if (string.Equals(request.ReceiptHandle, "receipt-poison-timeout", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref poisonDeleteAttempts);
                return Task.FromException<DeleteMessageResponse>(new TaskCanceledException("Simulated HTTP timeout."));
            }

            fake.DeletedReceipts.Add(request.ReceiptHandle!);
            return Task.FromResult(new DeleteMessageResponse());
        };

        await RunPoisonScenarioAsync(fake, client, poison).ConfigureAwait(false);

        poisonDeleteAttempts.Should().Be(1);
        fake.DeletedReceipts.Should().NotContain("receipt-poison-timeout");
        fake.DeletedReceipts.Should().Contain("receipt-good");
    }

    /// <summary>
    ///     Verifies a shutdown cancellation during poison deletion exits the consume loop without faulting.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task PoisonMessage_WhenDeleteIsCanceledByShutdown_ShouldStopCleanly()
    {
        var client = DispatchProxy.Create<IAmazonSQS, FakeSqsProxy>();
        var fake = (FakeSqsProxy) (object) client;

        var poison = new Message
        {
            MessageId = "poison-shutdown",
            Body = "!!!not-base64!!!",
            ReceiptHandle = "receipt-poison-shutdown",
            MessageAttributes = new Dictionary<string, MessageAttributeValue>(StringComparer.Ordinal)
            {
                [TransportHeaders.ContentEncoding] = new MessageAttributeValue
                {
                    DataType = "String",
                    StringValue = "base64"
                }
            }
        };

        var receiveCalls = 0;
        fake.ReceiveFunc = (_, cancellationToken) =>
        {
            if (Interlocked.Increment(ref receiveCalls) == 1)
            {
                return Task.FromResult(new ReceiveMessageResponse { Messages = [poison] });
            }

            return BlockUntilCancelledAsync(cancellationToken);
        };

        var deleteEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fake.DeleteFunc = async (_, cancellationToken) =>
        {
            deleteEntered.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return new DeleteMessageResponse();
        };

        var consumer = new SqsConsumer(client, new AwsSqsTransportOptions());
        await using (consumer.ConfigureAwait(false))
        {
            static Task OnMessage(TransportMessage message, CancellationToken token) => Task.CompletedTask;

            await consumer.StartAsync(
                new TransportConsumerOptions
                {
                    Destination = "https://sqs.us-east-1.amazonaws.com/123/orders",
                    ReceiveBatchSize = 1
                },
                OnMessage).ConfigureAwait(false);

            await deleteEntered.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            await consumer.StopAsync().ConfigureAwait(false);

            var wait = () => consumer.WaitUntilStoppedAsync();
            await wait.Should().NotThrowAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies an unexpected loop failure surfaces through the wait handle instead of the stop call.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task StopAsync_WhenLoopFaulted_ShouldRouteFaultToWaitUntilStoppedAsync()
    {
        var client = DispatchProxy.Create<IAmazonSQS, FakeSqsProxy>();
        var fake = (FakeSqsProxy) (object) client;
        fake.ReceiveFunc = (_, _) => throw new InvalidOperationException("Receive boom.");

        var consumer = new SqsConsumer(client, new AwsSqsTransportOptions());
        await using (consumer.ConfigureAwait(false))
        {
            static Task OnMessage(TransportMessage message, CancellationToken token) => Task.CompletedTask;

            await consumer.StartAsync(
                new TransportConsumerOptions
                {
                    Destination = "https://sqs.us-east-1.amazonaws.com/123/orders",
                    ReceiveBatchSize = 1
                },
                OnMessage).ConfigureAwait(false);

            var waitBeforeStop = () => consumer.WaitUntilStoppedAsync();
            await waitBeforeStop.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

            var stop = () => consumer.StopAsync();
            await stop.Should().NotThrowAsync().ConfigureAwait(false);

            var waitAfterStop = () => consumer.WaitUntilStoppedAsync();
            await waitAfterStop.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies transient receive failures back off and keep polling until a delivery arrives.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task Receive_TransientFailures_ShouldBackOffAndKeepPolling()
    {
        var client = DispatchProxy.Create<IAmazonSQS, FakeSqsProxy>();
        var fake = (FakeSqsProxy) (object) client;

        var good = new Message
        {
            MessageId = "good-1",
            Body = """{"ok":true}""",
            ReceiptHandle = "receipt-good"
        };

        var receiveCalls = 0;
        fake.ReceiveFunc = (request, cancellationToken) =>
        {
            var call = Interlocked.Increment(ref receiveCalls);

            if (call == 1)
            {
                throw new AmazonSQSException(
                    "slow down",
                    ErrorType.Sender,
                    "Throttling",
                    "req-throttled",
                    HttpStatusCode.TooManyRequests);
            }

            if (call == 2)
            {
                throw new AmazonClientException("request timeout");
            }

            if (call == 3)
            {
                return Task.FromResult(new ReceiveMessageResponse { Messages = [good] });
            }

            return BlockUntilCancelledAsync(cancellationToken);
        };

        var handled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new AwsSqsTransportOptions
        {
            PollBackoffInitial = TimeSpan.FromMilliseconds(10),
            PollBackoffMultiplier = 2.0,
            PollBackoffMax = TimeSpan.FromMilliseconds(100)
        };
        var consumer = new SqsConsumer(client, options);
        await using (consumer.ConfigureAwait(false))
        {
            await consumer.StartAsync(
                new TransportConsumerOptions
                {
                    Destination = "https://sqs.us-east-1.amazonaws.com/123/orders",
                    ReceiveBatchSize = 1
                },
                async (message, cancellationToken) =>
                {
                    await message.AcceptAsync(cancellationToken).ConfigureAwait(false);
                    handled.TrySetResult();
                }).ConfigureAwait(false);

            await handled.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            await consumer.StopAsync().ConfigureAwait(false);

            receiveCalls.Should().BeGreaterThanOrEqualTo(3);
            fake.DeletedReceipts.Should().Contain("receipt-good");
        }
    }

    /// <summary>
    ///     Verifies a permanent receive failure faults the wait handle while stop completes without throwing.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task Receive_PermanentServiceFailure_ShouldFaultWaitUntilStoppedAsyncAndNotStopAsync()
    {
        var client = DispatchProxy.Create<IAmazonSQS, FakeSqsProxy>();
        var fake = (FakeSqsProxy) (object) client;
        fake.ReceiveFunc = (_, _) => throw new AmazonSQSException(
            "queue does not exist",
            ErrorType.Sender,
            "AWS.SimpleQueueService.NonExistentQueue",
            "req-missing",
            HttpStatusCode.BadRequest);

        var consumer = new SqsConsumer(client, new AwsSqsTransportOptions());
        await using (consumer.ConfigureAwait(false))
        {
            static Task OnMessage(TransportMessage message, CancellationToken token) => Task.CompletedTask;

            await consumer.StartAsync(
                new TransportConsumerOptions
                {
                    Destination = "https://sqs.us-east-1.amazonaws.com/123/orders",
                    ReceiveBatchSize = 1
                },
                OnMessage).ConfigureAwait(false);

            var waitBeforeStop = () => consumer.WaitUntilStoppedAsync();
            await waitBeforeStop.Should().ThrowAsync<AmazonSQSException>().ConfigureAwait(false);

            var stop = () => consumer.StopAsync();
            await stop.Should().NotThrowAsync().ConfigureAwait(false);

            var waitAfterStop = () => consumer.WaitUntilStoppedAsync();
            await waitAfterStop.Should().ThrowAsync<AmazonSQSException>().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies cancelling the stop wait while a handler ignores cancellation keeps the loop handles, so a
    ///     restart is refused and a later stop finishes the drain.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task StopAsync_WhenCallerCancelsWaitWhileHandlerRuns_ShouldKeepHandlesUntilLaterStop()
    {
        var client = DispatchProxy.Create<IAmazonSQS, FakeSqsProxy>();
        var fake = (FakeSqsProxy) (object) client;

        var good = new Message
        {
            MessageId = "good-1",
            Body = """{"ok":true}""",
            ReceiptHandle = "receipt-good"
        };

        var receiveCalls = 0;
        fake.ReceiveFunc = (request, cancellationToken) =>
        {
            if (Interlocked.Increment(ref receiveCalls) == 1)
            {
                return Task.FromResult(new ReceiveMessageResponse { Messages = [good] });
            }

            return BlockUntilCancelledAsync(cancellationToken);
        };

        var handlerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHandler = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handlerCalls = 0;

        var consumer = new SqsConsumer(client, new AwsSqsTransportOptions());
        await using (consumer.ConfigureAwait(false))
        {
            await consumer.StartAsync(
                new TransportConsumerOptions
                {
                    Destination = "https://sqs.us-east-1.amazonaws.com/123/orders",
                    ReceiveBatchSize = 1
                },
                async (message, cancellationToken) =>
                {
                    if (Interlocked.Increment(ref handlerCalls) == 1)
                    {
                        handlerEntered.TrySetResult();
                        await releaseHandler.Task.ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);

            await handlerEntered.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);

            using var stopCts = new CancellationTokenSource();
            var stopTask = consumer.StopAsync(stopCts.Token);
            stopCts.Cancel();

            var stop = () => stopTask;
            await stop.Should().NotThrowAsync().ConfigureAwait(false);

            var restart = () => consumer.StartAsync(
                new TransportConsumerOptions
                {
                    Destination = "https://sqs.us-east-1.amazonaws.com/123/orders",
                    ReceiveBatchSize = 1
                },
                static (message, cancellationToken) => Task.CompletedTask);
            await restart.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

            releaseHandler.TrySetResult();
            await consumer.StopAsync().ConfigureAwait(false);

            await consumer.StartAsync(
                new TransportConsumerOptions
                {
                    Destination = "https://sqs.us-east-1.amazonaws.com/123/orders",
                    ReceiveBatchSize = 1
                },
                static (message, cancellationToken) => Task.CompletedTask).ConfigureAwait(false);
            await consumer.StopAsync().ConfigureAwait(false);
        }
    }

    private static async Task RunPoisonScenarioAsync(
        FakeSqsProxy fake,
        IAmazonSQS client,
        Message poison)
    {
        var queueUrl = "https://sqs.us-east-1.amazonaws.com/123/orders";
        var good = new Message
        {
            MessageId = "good-1",
            Body = """{"ok":true}""",
            ReceiptHandle = "receipt-good"
        };

        var receiveCalls = 0;
        fake.ReceiveFunc = (request, cancellationToken) =>
        {
            if (Interlocked.Increment(ref receiveCalls) == 1)
            {
                return Task.FromResult(new ReceiveMessageResponse
                {
                    Messages = [poison, good]
                });
            }

            return BlockUntilCancelledAsync(cancellationToken);
        };

        var handled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer = new SqsConsumer(client, new AwsSqsTransportOptions());
        await using (consumer.ConfigureAwait(false))
        {
            await consumer.StartAsync(
                new TransportConsumerOptions { Destination = queueUrl, ReceiveBatchSize = 10 },
                async (message, cancellationToken) =>
                {
                    await message.AcceptAsync(cancellationToken).ConfigureAwait(false);
                    handled.TrySetResult();
                }).ConfigureAwait(false);

            await handled.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            await consumer.StopAsync().ConfigureAwait(false);

            fake.DeletedReceipts.Should().Contain("receipt-good");
        }
    }

    private static async Task<ReceiveMessageResponse> BlockUntilCancelledAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        return new ReceiveMessageResponse { Messages = [] };
    }

    /// <summary>
    ///     An SQS client stand-in with scriptable receive and tracked settlement calls.
    /// </summary>
    // DispatchProxy.Create needs an unsealed proxy type.
    public class FakeSqsProxy : DispatchProxy
    {
        /// <summary>
        ///     Gets or sets the receive behavior invoked for each poll.
        /// </summary>
        public Func<ReceiveMessageRequest, CancellationToken, Task<ReceiveMessageResponse>>? ReceiveFunc { get; set; }

        /// <summary>
        ///     Gets or sets the delete behavior invoked when a message delete is requested.
        /// </summary>
        public Func<DeleteMessageRequest, CancellationToken, Task<DeleteMessageResponse>>? DeleteFunc { get; set; }

        /// <summary>
        ///     Gets the receipt handles deleted through delete calls, in call order.
        /// </summary>
        public List<string> DeletedReceipts { get; } = [];

        /// <summary>
        ///     Gets the receipt handles with a requested visibility change, in call order.
        /// </summary>
        public List<string> VisibilityChangedReceipts { get; } = [];

        /// <summary>
        ///     Intercepts SQS calls made during receive, settlement, and visibility extension.
        /// </summary>
        /// <param name="targetMethod">The intercepted client method.</param>
        /// <param name="args">The arguments passed to the client method.</param>
        /// <returns>The stand-in result for the intercepted call.</returns>
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);

            switch (targetMethod.Name)
            {
                case "ReceiveMessageAsync" when args![0] is ReceiveMessageRequest request:
                    var cancellationToken = args.Length > 1 && args[1] is CancellationToken token
                        ? token
                        : CancellationToken.None;
                    return ReceiveFunc?.Invoke(request, cancellationToken)
                        ?? Task.FromResult(new ReceiveMessageResponse { Messages = [] });
                case "DeleteMessageAsync" when args![0] is DeleteMessageRequest delete:
                    var deleteCancellationToken = args.Length > 1 && args[1] is CancellationToken deleteToken
                        ? deleteToken
                        : CancellationToken.None;

                    if (DeleteFunc is not null)
                    {
                        return DeleteFunc(delete, deleteCancellationToken);
                    }

                    DeletedReceipts.Add(delete.ReceiptHandle!);
                    return Task.FromResult(new DeleteMessageResponse());
                case "ChangeMessageVisibilityAsync" when args![0] is ChangeMessageVisibilityRequest change:
                    VisibilityChangedReceipts.Add(change.ReceiptHandle!);
                    return Task.FromResult(new ChangeMessageVisibilityResponse());
                default:
                    return DefaultFor(targetMethod.ReturnType);
            }
        }

        private static object? DefaultFor(Type returnType)
        {
            if (returnType == typeof(void))
            {
                return null;
            }

            if (returnType == typeof(Task))
            {
                return Task.CompletedTask;
            }

            if (returnType == typeof(ValueTask))
            {
                return default(ValueTask);
            }

            if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var resultType = returnType.GetGenericArguments()[0];
                var fromResult = typeof(Task).GetMethod(nameof(Task.FromResult))!;
                var generic = fromResult.MakeGenericMethod(resultType);
                return generic.Invoke(null, [resultType.IsValueType ? Activator.CreateInstance(resultType) : null]);
            }

            if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
            {
                return Activator.CreateInstance(returnType);
            }

            return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
        }
    }
}
