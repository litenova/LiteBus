using System.Diagnostics.Metrics;
using System.Reflection;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Abstractions.Exceptions;
using LiteBus.Inbox.Storage.InMemory;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Transport.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Inbox.UnitTests.Ingress;

/// <summary>
///     Verifies acknowledgement policy on <see cref="TransportInboxIngressConsumer" />.
/// </summary>
public sealed class TransportInboxIngressConsumerTests
{
    /// <summary>
    ///     Verifies negative restart timing is rejected instead of creating a tight reconnect loop.
    /// </summary>
    [Fact]
    public void HostOptions_WhenRetryIntervalIsNegative_ShouldThrow()
    {
        var options = new TransportInboxIngressHostOptions
        {
            RetryPollInterval = TimeSpan.FromTicks(-1)
        };

        var act = options.Validate;

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    ///     Verifies successful acceptance acknowledges the delivery.
    /// </summary>
    /// <returns>A task that completes when the acknowledgement assertion succeeds.</returns>
    [Fact]
    public async Task HandleDeliveryAsync_WhenAcceptSucceeds_ShouldAcknowledge()
    {
        var ackCount = 0;
        var nackRequeue = new List<bool>();
        var consumer = CreateConsumer(true);

        await InvokeHandleDeliveryAsync(
            consumer,
            CreateValidMessage(
                () =>
                {
                    ackCount++;
                    return Task.CompletedTask;
                },
                (requeue, _) =>
                {
                    nackRequeue.Add(requeue);
                    return Task.CompletedTask;
                })).ConfigureAwait(false);

        ackCount.Should().Be(1);
        nackRequeue.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies store capacity failures return the delivery to the queue so redelivery can succeed after the
    ///     store recovers instead of discarding the broker message.
    /// </summary>
    /// <returns>A task that completes when the requeue assertion succeeds.</returns>
    [Fact]
    public async Task HandleDeliveryAsync_WhenStorageFull_ShouldReturnToQueue()
    {
        var ackCount = 0;
        var nackRequeue = new List<bool>();
        var consumer = CreateConsumer(true, 1);
        var handler = GetHandler(consumer);

        await handler.AcceptAsync(CreateValidMessage(
            () => Task.CompletedTask,
            (_, _) => Task.CompletedTask)).ConfigureAwait(false);

        await InvokeHandleDeliveryAsync(
            consumer,
            CreateValidMessage(
                () =>
                {
                    ackCount++;
                    return Task.CompletedTask;
                },
                (requeue, _) =>
                {
                    nackRequeue.Add(requeue);
                    return Task.CompletedTask;
                })).ConfigureAwait(false);

        ackCount.Should().Be(0);
        nackRequeue.Should().ContainSingle().Which.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies transient failures return the delivery to the queue when requeue is enabled.
    /// </summary>
    /// <returns>A task that completes when the requeue assertion succeeds.</returns>
    [Fact]
    public async Task HandleDeliveryAsync_WhenTransientFailureAndRequeueEnabled_ShouldReturnToQueue()
    {
        var ackCount = 0;
        var nackRequeue = new List<bool>();
        var throwingInbox = new ThrowingInbox(new IOException("transient"));
        var consumer = CreateConsumer(true, inbox: throwingInbox);

        await InvokeHandleDeliveryAsync(
            consumer,
            CreateValidMessage(
                () =>
                {
                    ackCount++;
                    return Task.CompletedTask;
                },
                (requeue, _) =>
                {
                    nackRequeue.Add(requeue);
                    return Task.CompletedTask;
                })).ConfigureAwait(false);

        ackCount.Should().Be(0);
        nackRequeue.Should().ContainSingle().Which.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies an internal acceptance timeout that is not host shutdown returns the delivery to the queue
    ///     instead of discarding it.
    /// </summary>
    /// <returns>A task that completes when the requeue assertion succeeds.</returns>
    [Fact]
    public async Task HandleDeliveryAsync_WhenAcceptTimesOut_ShouldReturnToQueue()
    {
        var ackCount = 0;
        var nackRequeue = new List<bool>();
        var throwingInbox = new ThrowingInbox(new OperationCanceledException("accept timed out"));
        var consumer = CreateConsumer(true, inbox: throwingInbox);

        await InvokeHandleDeliveryAsync(
            consumer,
            CreateValidMessage(
                () =>
                {
                    ackCount++;
                    return Task.CompletedTask;
                },
                (requeue, _) =>
                {
                    nackRequeue.Add(requeue);
                    return Task.CompletedTask;
                })).ConfigureAwait(false);

        ackCount.Should().Be(0);
        nackRequeue.Should().ContainSingle().Which.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies authorization rejection is classified before inbox acceptance and discarded as a terminal ingress failure.
    /// </summary>
    /// <returns>A task that completes when the authorization policy assertion succeeds.</returns>
    [Fact]
    public async Task HandleDeliveryAsync_WhenAuthorizationRejects_ShouldDiscardWithoutAccept()
    {
        var ackCount = 0;
        var authorizationCount = 0;
        var nackRequeue = new List<bool>();
        var inbox = new RecordingInbox();
        var consumer = CreateConsumer(
            true,
            inbox: inbox,
            options: new TransportInboxIngressOptions
            {
                RequeueOnFailure = true,
                Safety = new TransportInboxIngressSafetyOptions
                {
                    RequireStableIdentity = false,
                    AuthorizeDeliveryAsync = (_, _) =>
                    {
                        authorizationCount++;
                        return Task.FromException(new InboxIngressException("delivery rejected"));
                    }
                }
            });

        await InvokeHandleDeliveryAsync(
            consumer,
            CreateValidMessage(
                () =>
                {
                    ackCount++;
                    return Task.CompletedTask;
                },
                (requeue, _) =>
                {
                    nackRequeue.Add(requeue);
                    return Task.CompletedTask;
                })).ConfigureAwait(false);

        authorizationCount.Should().Be(1);
        inbox.BatchAcceptCount.Should().Be(0);
        ackCount.Should().Be(0);
        nackRequeue.Should().ContainSingle().Which.Should().BeFalse();
    }

    /// <summary>
    ///     Verifies acknowledgement failure after accept records telemetry and returns the broker delivery to the queue.
    /// </summary>
    /// <returns>A task that completes when the acknowledgement assertion succeeds.</returns>
    [Fact]
    public async Task HandleDeliveryAsync_WhenAckFailsAfterAccept_ShouldNotDiscard()
    {
        long ackFailureCount = 0;
        var nackRequeue = new List<bool>();
        var inbox = new RecordingInbox();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == LiteBusInboxIngressTelemetry.MeterName &&
                instrument.Name == LiteBusInboxIngressTelemetry.AckFailedAfterAcceptInstrumentName)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, _, _) =>
            Interlocked.Add(ref ackFailureCount, measurement));
        listener.Start();
        var consumer = CreateConsumer(true, inbox: inbox);

        await InvokeHandleDeliveryAsync(
            consumer,
            CreateValidMessage(
                () => Task.FromException(new InvalidOperationException("ack failed")),
                (requeue, _) =>
                {
                    nackRequeue.Add(requeue);
                    return Task.CompletedTask;
                })).ConfigureAwait(false);

        inbox.BatchAcceptCount.Should().Be(1);
        nackRequeue.Should().ContainSingle().Which.Should().BeTrue();
        Volatile.Read(ref ackFailureCount).Should().BeGreaterThanOrEqualTo(1);
    }

    /// <summary>
    ///     Verifies batch buffering blocks additional deliveries until a flush releases admission slots.
    /// </summary>
    /// <returns>A task that completes when the backpressure assertion succeeds.</returns>
    [Fact]
    public async Task BatchAccept_WhenBufferFull_ShouldBlockUntilFlushCompletes()
    {
        var inbox = new SlowBatchInbox();

        var consumer = CreateConsumer(
            true,
            inbox: inbox,
            options: new TransportInboxIngressOptions
            {
                Safety = new TransportInboxIngressSafetyOptions
                {
                    BatchSize = 2,
                    EnableBatchAccept = true,
                    BatchMaxWait = TimeSpan.FromSeconds(30)
                }
            });

        var first = InvokeHandleDeliveryAsync(
            consumer,
            CreateValidMessage(
                () => Task.CompletedTask,
                (_, _) => Task.CompletedTask));

        var second = InvokeHandleDeliveryAsync(
            consumer,
            CreateValidMessage(
                () => Task.CompletedTask,
                (_, _) => Task.CompletedTask));

        await Task.Delay(100).ConfigureAwait(false);

        var thirdCompleted = false;

        var third = Task.Run(async () =>
        {
            await InvokeHandleDeliveryAsync(
                consumer,
                CreateValidMessage(
                    () => Task.CompletedTask,
                    (_, _) => Task.CompletedTask)).ConfigureAwait(false);

            thirdCompleted = true;
        });

        await Task.Delay(100).ConfigureAwait(false);
        thirdCompleted.Should().BeFalse();

        inbox.ReleaseAccept();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await third.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        thirdCompleted.Should().BeTrue();
        inbox.BatchAcceptCount.Should().Be(1);
        inbox.LastBatchItemCount.Should().Be(2);
    }

    /// <summary>
    ///     Verifies batch flush accepts and acknowledges successful deliveries when one delivery fails.
    /// </summary>
    /// <returns>A task that completes when the partial batch assertion succeeds.</returns>
    [Fact]
    public async Task BatchAccept_WhenOneDeliveryFails_ShouldAcknowledgeSuccessfulDeliveriesOnly()
    {
        var ackCount = 0;
        var nackRequeue = new List<bool>();

        var consumer = CreateConsumer(
            true,
            options: new TransportInboxIngressOptions
            {
                Safety = new TransportInboxIngressSafetyOptions
                {
                    BatchSize = 2,
                    EnableBatchAccept = true,
                    RequireStableIdentity = false
                }
            });

        var failing = CreateValidMessage(
            () =>
            {
                ackCount++;
                return Task.CompletedTask;
            },
            (requeue, _) =>
            {
                nackRequeue.Add(requeue);
                return Task.CompletedTask;
            },
            contractName: "missing.contract");

        var succeeding = CreateValidMessage(
            () =>
            {
                ackCount++;
                return Task.CompletedTask;
            },
            (_, _) => Task.CompletedTask);

        await InvokeHandleDeliveryAsync(consumer, failing).ConfigureAwait(false);
        await InvokeHandleDeliveryAsync(consumer, succeeding).ConfigureAwait(false);

        ackCount.Should().Be(1);
        nackRequeue.Should().ContainSingle().Which.Should().BeFalse();
    }

    /// <summary>
    ///     Verifies one broker settlement failure does not strand later deliveries or batch admission permits.
    /// </summary>
    /// <returns>A task that completes when both batches have been settled.</returns>
    [Fact]
    public async Task BatchAccept_WhenOneSettlementFails_ShouldContinueAndRestoreAdmission()
    {
        var ackAttemptCount = 0;
        var nackAttemptCount = 0;
        var inbox = new RecordingInbox();
        var consumer = CreateConsumer(
            true,
            inbox: inbox,
            options: new TransportInboxIngressOptions
            {
                Safety = new TransportInboxIngressSafetyOptions
                {
                    BatchSize = 3,
                    EnableBatchAccept = true,
                    RequireStableIdentity = false
                }
            });

        var failedSettlement = CreateValidMessage(
            () =>
            {
                ackAttemptCount++;
                return Task.FromException(new IOException("ack failed"));
            },
            (_, _) =>
            {
                nackAttemptCount++;
                return Task.FromException(new IOException("nack failed"));
            });

        await InvokeHandleDeliveryAsync(consumer, failedSettlement).ConfigureAwait(false);

        for (var index = 0; index < 5; index++)
        {
            await InvokeHandleDeliveryAsync(
                    consumer,
                    CreateValidMessage(
                        () =>
                        {
                            ackAttemptCount++;
                            return Task.CompletedTask;
                        },
                        (_, _) => Task.CompletedTask))
                .WaitAsync(TimeSpan.FromSeconds(2))
                .ConfigureAwait(false);
        }

        inbox.BatchAcceptCount.Should().Be(2);
        ackAttemptCount.Should().Be(6);
        nackAttemptCount.Should().Be(1);
    }

    /// <summary>
    ///     Verifies partial batches flush after BatchMaxWait even when the batch size is not reached.
    /// </summary>
    /// <returns>A task that completes when the batch flush assertion succeeds.</returns>
    [Fact]
    public async Task BatchAccept_ShouldFlushPartialBatchAfterBatchMaxWait()
    {
        var batchWait = TimeSpan.FromMilliseconds(150);
        var inbox = new RecordingInbox();

        var consumer = CreateConsumer(
            true,
            inbox: inbox,
            options: new TransportInboxIngressOptions
            {
                Safety = new TransportInboxIngressSafetyOptions
                {
                    BatchSize = 10,
                    EnableBatchAccept = true,
                    BatchMaxWait = batchWait
                }
            });

        await InvokeHandleDeliveryAsync(consumer, CreateValidMessage(
            () => Task.CompletedTask,
            (_, _) => Task.CompletedTask)).ConfigureAwait(false);

        inbox.BatchAcceptCount.Should().Be(0);

        var deadline = DateTime.UtcNow + batchWait + TimeSpan.FromSeconds(2);

        while (DateTime.UtcNow < deadline && inbox.BatchAcceptCount == 0)
        {
            await Task.Delay(25).ConfigureAwait(false);
        }

        inbox.BatchAcceptCount.Should().Be(1);
    }

    /// <summary>
    ///     Verifies host cancellation stops the transport consumer once with a cleanup-safe token.
    /// </summary>
    /// <returns>A task that completes when shutdown has finished.</returns>
    [Fact]
    public async Task ExecuteAsync_WhenHostStops_ShouldAwaitOneUncancelledConsumerStop()
    {
        var transportConsumer = new RecordingLifecycleConsumer();
        var consumer = CreateConsumer(
            true,
            messageConsumer: transportConsumer,
            hostOptions: new TransportInboxIngressHostOptions
            {
                Enabled = true,
                RetryPollInterval = TimeSpan.Zero
            });
        using var stoppingSource = new CancellationTokenSource();

        var execution = consumer.ExecuteAsync(stoppingSource.Token);
        await transportConsumer.Waiting.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);

        await stoppingSource.CancelAsync().ConfigureAwait(false);
        await execution.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);

        transportConsumer.StopCallCount.Should().Be(1);
        transportConsumer.StopTokenCanBeCanceled.Should().BeFalse();
    }

    /// <summary>
    ///     Verifies a delivery after dispose ends like shutdown without recreating the admission gate.
    /// </summary>
    /// <returns>A task that completes when the shutdown-equivalent assertion succeeds.</returns>
    [Fact]
    public async Task HandleDeliveryAsync_AfterDispose_ShouldEndLikeShutdown()
    {
        var consumer = CreateConsumer(
            true,
            options: new TransportInboxIngressOptions
            {
                Safety = new TransportInboxIngressSafetyOptions
                {
                    BatchSize = 2,
                    EnableBatchAccept = true,
                    RequireStableIdentity = false
                }
            });

        consumer.Dispose();

        var act = () => InvokeHandleDeliveryAsync(
            consumer,
            CreateValidMessage(
                () => Task.CompletedTask,
                (_, _) => Task.CompletedTask));

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);

        var admissionField = typeof(TransportInboxIngressConsumer).GetField(
                                 "_batchAdmission",
                                 BindingFlags.NonPublic | BindingFlags.Instance) ??
                             throw new InvalidOperationException("_batchAdmission not found.");
        admissionField.GetValue(consumer).Should().BeNull();
    }

    /// <summary>
    ///     Invokes the private delivery handler on the ingress consumer.
    /// </summary>
    /// <param name="consumer">The ingress consumer under test.</param>
    /// <param name="message">The synthetic delivery.</param>
    /// <returns>A task that completes when the delivery is handled.</returns>
    private static Task InvokeHandleDeliveryAsync(TransportInboxIngressConsumer consumer, TransportMessage message)
    {
        var method = typeof(TransportInboxIngressConsumer).GetMethod(
                         "HandleDeliveryAsync",
                         BindingFlags.NonPublic | BindingFlags.Instance) ??
                     throw new InvalidOperationException("HandleDeliveryAsync not found.");

        return (Task) method.Invoke(consumer, [message, CancellationToken.None])!;
    }

    /// <summary>
    ///     Gets the ingress handler wired into the consumer.
    /// </summary>
    /// <param name="consumer">The ingress consumer under test.</param>
    /// <returns>The handler instance.</returns>
    private static TransportInboxIngressHandler GetHandler(TransportInboxIngressConsumer consumer)
    {
        var field = typeof(TransportInboxIngressConsumer).GetField(
                        "_handler",
                        BindingFlags.NonPublic | BindingFlags.Instance) ??
                    throw new InvalidOperationException("_handler not found.");

        return (TransportInboxIngressHandler) field.GetValue(consumer)!;
    }

    /// <summary>
    ///     Creates an ingress consumer wired to a real handler and optional inbox store.
    /// </summary>
    /// <param name="requeueOnFailure">The requeue policy configured on ingress options.</param>
    /// <param name="inboxCapacity">The optional inbox capacity limit.</param>
    /// <param name="inbox">The optional inbox implementation.</param>
    /// <param name="options">The optional ingress options overriding defaults.</param>
    /// <param name="messageConsumer">The optional transport consumer implementation.</param>
    /// <param name="hostOptions">The optional ingress host options.</param>
    /// <returns>The configured ingress consumer.</returns>
    private static TransportInboxIngressConsumer CreateConsumer(
        bool requeueOnFailure,
        int? inboxCapacity = null,
        IInbox? inbox = null,
        TransportInboxIngressOptions? options = null,
        IMessageConsumer? messageConsumer = null,
        TransportInboxIngressHostOptions? hostOptions = null)
    {
        var contractRegistry = new MessageContractRegistry();
        contractRegistry.Register<ProbeCommand>("probe.command");

        inbox ??= InboxWriterTestFactory.Create(
            new InMemoryInboxStore(new InMemoryInboxStoreOptions
            {
                Capacity = inboxCapacity ?? 100
            }),
            contractRegistry,
            new SystemTextJsonMessageSerializer(),
            TimeProvider.System);

        options ??= new TransportInboxIngressOptions
        {
            RequeueOnFailure = requeueOnFailure,
            Safety = new TransportInboxIngressSafetyOptions
            {
                RequireStableIdentity = false
            }
        };

        var handler = new TransportInboxIngressHandler(
            inbox,
            contractRegistry,
            new SystemTextJsonMessageSerializer(),
            options);

        return new TransportInboxIngressConsumer(
            messageConsumer ?? new FakeMessageConsumer(),
            handler,
            options,
            hostOptions ?? new TransportInboxIngressHostOptions { Enabled = false },
            NullLogger<TransportInboxIngressConsumer>.Instance);
    }

    /// <summary>
    ///     Creates a valid transport delivery for the registered probe contract.
    /// </summary>
    /// <param name="ack">The acknowledgement delegate.</param>
    /// <param name="nack">The negative-acknowledgement delegate.</param>
    /// <returns>A transport message for ingress consumer tests.</returns>
    private static TransportMessage CreateValidMessage(
        Func<Task> ack,
        Func<bool, CancellationToken, Task> nack,
        string contractName = "probe.command")
    {
        var messageId = Guid.NewGuid().ToString("D");

        return new TransportMessage
        {
            Body = """{"value":1}"""u8.ToArray(),
            MessageId = messageId,
            Headers = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [TransportHeaders.ContractName] = contractName,
                [TransportHeaders.ContractVersion] = "1",
                [TransportHeaders.MessageId] = messageId
            },
            AckAsync = _ => ack(),
            NackAsync = nack
        };
    }

    /// <summary>
    ///     Probe command type used by ingress consumer tests.
    /// </summary>
    private sealed record ProbeCommand(int Value);

    /// <summary>
    ///     Blocks batch accept until released so ingress backpressure can be observed.
    /// </summary>
    private sealed class SlowBatchInbox : IInbox
    {
        /// <summary>
        ///     Gets the gate that blocks <see cref="AcceptBatchAsync" /> until released.
        /// </summary>
        private readonly TaskCompletionSource _acceptGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        ///     Gets the number of batch accept calls observed.
        /// </summary>
        public int BatchAcceptCount { get; private set; }

        /// <summary>
        ///     Gets the item count from the most recent batch accept call.
        /// </summary>
        public int LastBatchItemCount { get; private set; }

        /// <inheritdoc />
        public Task<InboxReceipt<TMessage>> AcceptAsync<TMessage>(
            InboxAcceptItem<TMessage> item,
            CancellationToken cancellationToken = default)
            where TMessage : notnull
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc />
        public async Task<InboxReceipt> AcceptAsync(
            InboxAcceptItem item,
            CancellationToken cancellationToken = default)
        {
            await _acceptGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            BatchAcceptCount++;
            return new InboxReceipt
            {
                Id = Guid.NewGuid(),
                MessageType = item.Message.GetType(),
                Contract = new MessageContractReference { Name = "probe.command", Version = 1 },
                AcceptedAt = DateTimeOffset.UtcNow,
                Trace = MessageTrace.None.Instance,
                Tenant = TenantScope.Unscoped.Instance
            };
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<InboxReceipt>> AcceptBatchAsync(
            IReadOnlyList<InboxAcceptItem> items,
            CancellationToken cancellationToken = default)
        {
            await _acceptGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            LastBatchItemCount = items.Count;
            BatchAcceptCount++;
            return [];
        }

        /// <summary>
        ///     Releases the blocked batch accept call.
        /// </summary>
        public void ReleaseAccept()
        {
            _acceptGate.TrySetResult();
        }
    }

    /// <summary>
    ///     Records inbox batch accept calls.
    /// </summary>
    private sealed class RecordingInbox : IInbox
    {
        /// <summary>
        ///     Gets the number of single accept calls observed.
        /// </summary>
        public int BatchAcceptCount { get; private set; }

        /// <inheritdoc />
        public Task<InboxReceipt<TMessage>> AcceptAsync<TMessage>(
            InboxAcceptItem<TMessage> item,
            CancellationToken cancellationToken = default)
            where TMessage : notnull
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc />
        public Task<InboxReceipt> AcceptAsync(
            InboxAcceptItem item,
            CancellationToken cancellationToken = default)
        {
            BatchAcceptCount++;
            return Task.FromResult(new InboxReceipt
            {
                Id = Guid.NewGuid(),
                MessageType = item.Message.GetType(),
                Contract = new MessageContractReference { Name = "probe.command", Version = 1 },
                AcceptedAt = DateTimeOffset.UtcNow,
                Trace = MessageTrace.None.Instance,
                Tenant = TenantScope.Unscoped.Instance
            });
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<InboxReceipt>> AcceptBatchAsync(
            IReadOnlyList<InboxAcceptItem> items,
            CancellationToken cancellationToken = default)
        {
            BatchAcceptCount++;
            return Task.FromResult<IReadOnlyList<InboxReceipt>>([]);
        }
    }

    /// <summary>
    ///     Inbox test double that throws the configured exception on every accept call.
    /// </summary>
    private sealed class ThrowingInbox : IInbox
    {
        /// <summary>
        ///     Gets the exception thrown on accept.
        /// </summary>
        private readonly Exception _exception;

        /// <summary>
        ///     Initializes a new instance of the <see cref="ThrowingInbox" /> class.
        /// </summary>
        /// <param name="exception">The exception thrown on accept.</param>
        public ThrowingInbox(Exception exception)
        {
            _exception = exception;
        }

        /// <inheritdoc />
        public Task<InboxReceipt<TMessage>> AcceptAsync<TMessage>(
            InboxAcceptItem<TMessage> item,
            CancellationToken cancellationToken = default)
            where TMessage : notnull
        {
            throw _exception;
        }

        /// <inheritdoc />
        public Task<InboxReceipt> AcceptAsync(
            InboxAcceptItem item,
            CancellationToken cancellationToken = default)
        {
            throw _exception;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<InboxReceipt>> AcceptBatchAsync(
            IReadOnlyList<InboxAcceptItem> items,
            CancellationToken cancellationToken = default)
        {
            return Task.FromException<IReadOnlyList<InboxReceipt>>(_exception);
        }
    }

    /// <summary>
    ///     Fake transport consumer satisfying ingress consumer dependencies.
    /// </summary>
    private sealed class FakeMessageConsumer : IMessageConsumer
    {
        /// <inheritdoc />
        public Task StartAsync(
            TransportConsumerOptions options,
            Func<TransportMessage, CancellationToken, Task> handler,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task WaitUntilStoppedAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    ///     Records transport consumer lifecycle calls while holding the active wait until cancellation.
    /// </summary>
    private sealed class RecordingLifecycleConsumer : IMessageConsumer
    {
        /// <summary>
        ///     Signals that the ingress loop reached the active consumer wait.
        /// </summary>
        private readonly TaskCompletionSource _waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        ///     Gets the task that signals when the consumer is waiting for shutdown.
        /// </summary>
        public Task Waiting => _waiting.Task;

        /// <summary>
        ///     Gets the number of stop calls observed by this consumer.
        /// </summary>
        public int StopCallCount { get; private set; }

        /// <summary>
        ///     Gets a value indicating whether the last stop token could be canceled.
        /// </summary>
        public bool StopTokenCanBeCanceled { get; private set; }

        /// <inheritdoc />
        public Task StartAsync(
            TransportConsumerOptions options,
            Func<TransportMessage, CancellationToken, Task> handler,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            StopCallCount++;
            StopTokenCanBeCanceled = cancellationToken.CanBeCanceled;
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task WaitUntilStoppedAsync(CancellationToken cancellationToken = default)
        {
            _waiting.TrySetResult();
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}
