using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;
using OrderPlacedEvent = LiteBus.Outbox.UnitTests.Testing.OutboxTestingHarness.OrderPlacedEvent;
using PaymentTakenEvent = LiteBus.Outbox.UnitTests.Testing.OutboxTestingHarness.PaymentTakenEvent;

namespace LiteBus.Outbox.UnitTests.Testing;

/// <summary>
///     Verifies typed reads, one-hop delivery, visibility-forced drains, and published redelivery through
///     <see cref="OutboxTestHarness" />.
/// </summary>
[Collection("Sequential")]
public sealed class OutboxTestHarnessTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies a null service provider is rejected by the constructor and the factory.
    /// </summary>
    [Fact]
    public void Constructor_when_services_are_null_should_throw()
    {
        Action construct = () => _ = new OutboxTestHarness(null!);
        Action create = () => OutboxTestHarness.Create(null!);

        construct.Should().Throw<ArgumentNullException>();
        create.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies staged reads return the exact deserialized payloads for the requested status only.
    /// </summary>
    [Fact]
    public async Task ReadStagedAsync_should_return_typed_payloads_for_the_requested_status()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var firstOrderId = Guid.NewGuid();
        var secondOrderId = Guid.NewGuid();

        await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = firstOrderId })).ConfigureAwait(false);
        await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = secondOrderId })).ConfigureAwait(false);
        await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<PaymentTakenEvent>.From(new PaymentTakenEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);

        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());
        var staged = await sut.ReadStagedAsync<OrderPlacedEvent>().ConfigureAwait(false);

        staged.Should().HaveCount(2);
        staged.Select(envelope => envelope.Message.OrderId).Should().BeEquivalentTo([firstOrderId, secondOrderId]);
        staged.Should().OnlyContain(envelope => envelope.Envelope.ContractName == "orders.placed");
        staged.Should().OnlyContain(envelope => envelope.Envelope.Status == OutboxStatus.Pending);
        staged.Should().OnlyContain(envelope => envelope.Envelope.AttemptCount == 0);
    }

    /// <summary>
    ///     Verifies a null status reads every status and a published filter reads only published rows.
    /// </summary>
    [Fact]
    public async Task ReadStagedAsync_when_status_is_null_should_read_every_status()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());

        await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);
        await sut.DrainAllAsync().ConfigureAwait(false);
        await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);

        var everyStatus = await sut.ReadStagedAsync<OrderPlacedEvent>(status: null).ConfigureAwait(false);
        var published = await sut.ReadStagedAsync<OrderPlacedEvent>(status: OutboxStatus.Published).ConfigureAwait(false);
        var pending = await sut.ReadStagedAsync<OrderPlacedEvent>().ConfigureAwait(false);

        everyStatus.Should().HaveCount(2);
        published.Should().ContainSingle();
        pending.Should().ContainSingle();
    }

    /// <summary>
    ///     Verifies the tenant filter narrows staged reads to one tenant.
    /// </summary>
    [Fact]
    public async Task ReadStagedAsync_when_tenant_is_supplied_should_read_only_that_tenant()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());
        var tenantAOrderId = Guid.NewGuid();

        await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(
                new OrderPlacedEvent { OrderId = tenantAOrderId },
                OutboxEnqueueMetadata.Immediate with { Tenant = new TenantScope.Isolated("tenant-a") })).ConfigureAwait(false);
        await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(
                new OrderPlacedEvent { OrderId = Guid.NewGuid() },
                OutboxEnqueueMetadata.Immediate with { Tenant = new TenantScope.Isolated("tenant-b") })).ConfigureAwait(false);

        var tenantA = await sut.ReadStagedAsync<OrderPlacedEvent>(tenantId: "tenant-a").ConfigureAwait(false);
        var allTenants = await sut.ReadStagedAsync<OrderPlacedEvent>().ConfigureAwait(false);

        tenantA.Should().ContainSingle();
        tenantA[0].Message.OrderId.Should().Be(tenantAOrderId);
        allTenants.Should().HaveCount(2);
    }

    /// <summary>
    ///     Verifies the handler filter narrows staged reads to envelopes addressed to one handler.
    /// </summary>
    [Fact]
    public async Task ReadStagedAsync_when_handler_is_supplied_should_read_only_that_handler()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());
        var handlerAOrderId = Guid.NewGuid();

        await StageRawEnvelopeAsync(harness, handlerAOrderId, "HandlerA").ConfigureAwait(false);
        await StageRawEnvelopeAsync(harness, Guid.NewGuid(), "HandlerB").ConfigureAwait(false);

        var handlerA = await sut.ReadStagedAsync<OrderPlacedEvent>(handler: "HandlerA").ConfigureAwait(false);

        handlerA.Should().ContainSingle();
        handlerA[0].Message.OrderId.Should().Be(handlerAOrderId);
        handlerA[0].Envelope.Handler.Should().Be("HandlerA");
    }

    /// <summary>
    ///     Verifies dead-letter reads expose the attempt count, last error, and contract name of the failed row.
    /// </summary>
    [Fact]
    public async Task ReadDeadLettersAsync_should_return_typed_envelopes_with_failure_details()
    {
        var harness = new OutboxTestingHarness(new RetryOptions
        {
            MaxAttempts = 1,
            InitialDelay = TimeSpan.Zero,
            UseJitter = false
        });
        harness.Dispatcher.FailAlways("orders.placed", new InvalidOperationException("dispatch failed"));
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());
        var orderId = Guid.NewGuid();

        await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = orderId })).ConfigureAwait(false);
        await harness.Processor.ProcessPendingAsync().ConfigureAwait(false);

        var deadLetters = await sut.ReadDeadLettersAsync<OrderPlacedEvent>().ConfigureAwait(false);
        var pending = await sut.ReadStagedAsync<OrderPlacedEvent>().ConfigureAwait(false);

        deadLetters.Should().ContainSingle();
        deadLetters[0].Message.OrderId.Should().Be(orderId);
        deadLetters[0].Envelope.Status.Should().Be(OutboxStatus.DeadLettered);
        deadLetters[0].Envelope.AttemptCount.Should().Be(1);
        deadLetters[0].Envelope.LastError.Should().Contain("dispatch failed");
        deadLetters[0].Envelope.ContractName.Should().Be("orders.placed");
        pending.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies unfiltered envelope reads page through the whole store and message-id reads stay narrow.
    /// </summary>
    [Fact]
    public async Task ReadEnvelopesAsync_should_page_through_every_matching_row()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());
        Guid trackedId = Guid.Empty;

        for (var index = 0; index < 205; index++)
        {
            var receipt = await harness.Writer.EnqueueAsync(
                OutboxEnqueueItem<PaymentTakenEvent>.From(new PaymentTakenEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);

            if (index == 0)
            {
                trackedId = receipt.Id;
            }
        }

        var all = await sut.ReadEnvelopesAsync().ConfigureAwait(false);
        var tracked = await sut.ReadEnvelopesAsync(new OutboxMessageFilter { MessageId = trackedId }).ConfigureAwait(false);

        all.Should().HaveCount(205);
        tracked.Should().ContainSingle();
        tracked[0].Id.Should().Be(trackedId);
    }

    /// <summary>
    ///     Verifies one hop delivers only the captured snapshot and leaves follow-on envelopes staged during
    ///     delivery pending.
    /// </summary>
    [Fact]
    public async Task DeliverOneHopAsync_should_leave_follow_on_envelopes_pending()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false }, batchSize: 1);
        var followOnDispatcher = new ScriptedOutboxDispatcher(new FollowOnDispatcher(harness));
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider(dispatcher: followOnDispatcher));

        for (var index = 0; index < 3; index++)
        {
            await harness.Writer.EnqueueAsync(
                OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);
        }

        var hop = await sut.DeliverOneHopAsync().ConfigureAwait(false);

        hop.LeasedCount.Should().Be(3);
        hop.SucceededCount.Should().Be(3);
        harness.Store.GetAll(OutboxStatus.Published).Should().HaveCount(3);

        var followOns = await sut.ReadStagedAsync<PaymentTakenEvent>().ConfigureAwait(false);
        followOns.Should().HaveCount(3);

        var drain = await sut.DrainAllAsync().ConfigureAwait(false);
        drain.SucceededCount.Should().Be(3);
        harness.Store.GetAll(OutboxStatus.Published).Should().HaveCount(6);
    }

    /// <summary>
    ///     Verifies one hop respects future visibility unless the caller ignores the delay.
    /// </summary>
    [Fact]
    public async Task DeliverOneHopAsync_should_respect_visibility_until_the_delay_is_ignored()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());
        var visibleAt = harness.Clock.GetUtcNow().AddHours(1);

        var receipt = await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.ScheduledAt(
                new OrderPlacedEvent { OrderId = Guid.NewGuid() },
                visibleAt)).ConfigureAwait(false);

        var respectfulHop = await sut.DeliverOneHopAsync().ConfigureAwait(false);
        respectfulHop.LeasedCount.Should().Be(0);
        harness.Store.Get(receipt.Id).Status.Should().Be(OutboxStatus.Pending);

        var forcedHop = await sut.DeliverOneHopAsync(ignoreVisibilityDelay: true).ConfigureAwait(false);
        forcedHop.LeasedCount.Should().Be(1);
        forcedHop.SucceededCount.Should().Be(1);
        harness.Store.Get(receipt.Id).Status.Should().Be(OutboxStatus.Published);
    }

    /// <summary>
    ///     Verifies the visibility-ahead bound captures near future envelopes and leaves farther ones pending.
    /// </summary>
    [Fact]
    public async Task DeliverOneHopAsync_when_max_visibility_ahead_is_supplied_should_capture_only_inside_the_bound()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());
        var now = harness.Clock.GetUtcNow();

        var nearReceipt = await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.ScheduledAt(
                new OrderPlacedEvent { OrderId = Guid.NewGuid() },
                now.AddMinutes(30))).ConfigureAwait(false);
        var farReceipt = await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.ScheduledAt(
                new OrderPlacedEvent { OrderId = Guid.NewGuid() },
                now.AddHours(2))).ConfigureAwait(false);

        var hop = await sut.DeliverOneHopAsync(maxVisibilityAhead: TimeSpan.FromHours(1)).ConfigureAwait(false);

        hop.LeasedCount.Should().Be(1);
        harness.Store.Get(nearReceipt.Id).Status.Should().Be(OutboxStatus.Published);
        harness.Store.Get(farReceipt.Id).Status.Should().Be(OutboxStatus.Pending);
    }

    /// <summary>
    ///     Verifies a negative visibility-ahead bound is rejected before any capture runs.
    /// </summary>
    [Fact]
    public async Task DeliverOneHopAsync_when_max_visibility_ahead_is_negative_should_throw()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());

        Func<Task> act = () => sut.DeliverOneHopAsync(maxVisibilityAhead: TimeSpan.FromMinutes(-1));

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies an ignored-visibility drain flushes a failed envelope whose retry visibility is in the future.
    /// </summary>
    [Fact]
    public async Task DrainAllAsync_when_visibility_is_ignored_should_flush_a_backoff_delayed_failure()
    {
        var harness = new OutboxTestingHarness(new RetryOptions
        {
            MaxAttempts = 3,
            InitialDelay = TimeSpan.FromSeconds(60),
            UseJitter = false
        });
        harness.Dispatcher.FailNext("orders.placed", new InvalidOperationException("dispatch failed"));
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());

        var receipt = await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);
        await harness.Processor.ProcessPendingAsync().ConfigureAwait(false);
        harness.Store.Get(receipt.Id).Status.Should().Be(OutboxStatus.Failed);

        var respectfulDrain = await sut.DrainAllAsync().ConfigureAwait(false);
        respectfulDrain.LeasedCount.Should().Be(0);
        harness.Store.Get(receipt.Id).Status.Should().Be(OutboxStatus.Failed);

        var forcedDrain = await sut.DrainAllAsync(ignoreVisibilityDelay: true).ConfigureAwait(false);
        forcedDrain.SucceededCount.Should().Be(1);

        var published = harness.Store.Get(receipt.Id);
        published.Status.Should().Be(OutboxStatus.Published);
        published.AttemptCount.Should().Be(2);
    }

    /// <summary>
    ///     Verifies a drain that ignores visibility fails once its pass budget is spent on a message that
    ///     never settles.
    /// </summary>
    [Fact]
    public async Task DrainAllAsync_when_work_remains_after_max_passes_should_throw()
    {
        var harness = new OutboxTestingHarness(new RetryOptions
        {
            MaxAttempts = 100,
            InitialDelay = TimeSpan.Zero,
            UseJitter = false
        });
        harness.Dispatcher.FailAlways("orders.placed", new InvalidOperationException("dispatch failed"));
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());

        await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);

        Func<Task> act = () => sut.DrainAllAsync(ignoreVisibilityDelay: true, maxPasses: 3);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*still captured*").ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies the drain waits for tracked immediate dispatches before capturing, so an envelope staged
    ///     while the wait runs is delivered by the same drain.
    /// </summary>
    [Fact]
    public async Task DrainAllAsync_should_wait_for_in_flight_immediate_dispatches_before_capturing()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var stagedDuringWait = false;
        var monitor = new FakeImmediateDispatchMonitor(async () =>
        {
            if (stagedDuringWait)
            {
                return;
            }

            stagedDuringWait = true;
            await harness.Writer.EnqueueAsync(
                OutboxEnqueueItem<PaymentTakenEvent>.From(new PaymentTakenEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);
        });
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider(monitor: monitor));

        var drain = await sut.DrainAllAsync().ConfigureAwait(false);

        monitor.WaitCalls.Should().BeGreaterThan(0);
        drain.SucceededCount.Should().Be(1);
        harness.Store.GetAll(OutboxStatus.Published).Should().ContainSingle();
    }

    /// <summary>
    ///     Verifies delivery falls back to processor passes when the provider registered no targeted lease roles.
    /// </summary>
    [Fact]
    public async Task DeliverOneHopAsync_when_targeted_roles_are_missing_should_deliver_through_the_processor()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false }, batchSize: 1);
        var services = new ServiceCollection();
        services.AddSingleton<IOutboxProcessor>(harness.Processor);
        services.AddSingleton<IOutboxMessageQuery>(harness.Store);
        services.AddSingleton<TimeProvider>(harness.Clock);
        var sut = new OutboxTestHarness(services.BuildServiceProvider());

        for (var index = 0; index < 2; index++)
        {
            await harness.Writer.EnqueueAsync(
                OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);
        }

        var hop = await sut.DeliverOneHopAsync().ConfigureAwait(false);

        hop.LeasedCount.Should().Be(2);
        hop.SucceededCount.Should().Be(2);
        harness.Store.GetAll(OutboxStatus.Published).Should().HaveCount(2);
    }

    /// <summary>
    ///     Verifies redelivery replays the exact published payload through the dispatcher without mutating the
    ///     stored published row.
    /// </summary>
    [Fact]
    public async Task RedeliverAsync_should_replay_the_published_payload_without_mutating_the_row()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());

        var receipt = await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);
        await sut.DrainAllAsync().ConfigureAwait(false);

        var before = harness.Store.Get(receipt.Id);
        before.Status.Should().Be(OutboxStatus.Published);
        harness.Dispatcher.Clear();

        await sut.RedeliverAsync(receipt.Id).ConfigureAwait(false);

        harness.Dispatcher.AttemptedEnvelopes.Should().ContainSingle();
        var replayed = harness.Dispatcher.AttemptedEnvelopes[0];
        replayed.Id.Should().Be(receipt.Id);
        replayed.Payload.Should().Be(before.Payload);
        replayed.ContractName.Should().Be(before.ContractName);
        replayed.ContractVersion.Should().Be(before.ContractVersion);

        var after = harness.Store.Get(receipt.Id);
        after.Status.Should().Be(before.Status);
        after.AttemptCount.Should().Be(before.AttemptCount);
        after.PublishedAt.Should().Be(before.PublishedAt);
        after.Payload.Should().Be(before.Payload);
    }

    /// <summary>
    ///     Verifies redelivery rejects unknown identifiers and envelopes that are not published yet.
    /// </summary>
    [Fact]
    public async Task RedeliverAsync_when_envelope_is_missing_or_not_published_should_throw()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var sut = new OutboxTestHarness(harness.BuildHarnessProvider());

        var receipt = await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<OrderPlacedEvent>.From(new OrderPlacedEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);

        Func<Task> unknown = () => sut.RedeliverAsync(Guid.NewGuid());
        Func<Task> pending = () => sut.RedeliverAsync(receipt.Id);

        await unknown.Should().ThrowAsync<InvalidOperationException>().WithMessage("*no outbox envelope*").ConfigureAwait(false);
        await pending.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Published*").ConfigureAwait(false);
        harness.Store.Get(receipt.Id).Status.Should().Be(OutboxStatus.Pending);
    }

    /// <summary>
    ///     Stages one raw pending envelope addressed to a named handler.
    /// </summary>
    /// <param name="harness">The harness whose store and clock stage the envelope.</param>
    /// <param name="orderId">The order identifier carried by the payload.</param>
    /// <param name="handler">The handler name stored on the envelope.</param>
    /// <returns>A task that completes when the envelope is stored.</returns>
    private static async Task StageRawEnvelopeAsync(OutboxTestingHarness harness, Guid orderId, string handler)
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var payload = await serializer
            .SerializeAsync(new OrderPlacedEvent { OrderId = orderId })
            .ConfigureAwait(false);

        await harness.Store.AddAsync(new OutboxEnvelope
        {
            Id = Guid.NewGuid(),
            ContractName = "orders.placed",
            ContractVersion = 1,
            Payload = payload,
            Handler = handler,
            CreatedAt = harness.Clock.GetUtcNow(),
            VisibleAfter = null,
            AttemptCount = 0,
            Status = OutboxStatus.Pending
        }).ConfigureAwait(false);
    }

    /// <summary>
    ///     Dispatcher double that stages a payment-taken follow-on envelope whenever an order-placed envelope
    ///     is dispatched.
    /// </summary>
    private sealed class FollowOnDispatcher : IOutboxDispatcher
    {
        /// <summary>
        ///     Gets the harness whose writer stages the follow-on envelopes.
        /// </summary>
        private readonly OutboxTestingHarness _harness;

        /// <summary>
        ///     Initializes a new instance of the <see cref="FollowOnDispatcher" /> class.
        /// </summary>
        /// <param name="harness">The harness whose writer stages the follow-on envelopes.</param>
        internal FollowOnDispatcher(OutboxTestingHarness harness)
        {
            _harness = harness;
        }

        /// <inheritdoc />
        public async Task DispatchAsync(OutboxEnvelope message, CancellationToken cancellationToken = default)
        {
            if (message.ContractName == "orders.placed")
            {
                await _harness.Writer.EnqueueAsync(
                    OutboxEnqueueItem<PaymentTakenEvent>.From(new PaymentTakenEvent { OrderId = Guid.NewGuid() }),
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Immediate dispatch monitor double that runs one scripted action on every wait.
    /// </summary>
    private sealed class FakeImmediateDispatchMonitor : IOutboxImmediateDispatchMonitor
    {
        /// <summary>
        ///     Gets or sets the action run when a waiter arrives.
        /// </summary>
        private readonly Func<Task> _onWait;

        /// <summary>
        ///     Initializes a new instance of the <see cref="FakeImmediateDispatchMonitor" /> class.
        /// </summary>
        /// <param name="onWait">The action run when a waiter arrives.</param>
        internal FakeImmediateDispatchMonitor(Func<Task> onWait)
        {
            _onWait = onWait;
        }

        /// <inheritdoc />
        public int InFlightCount => 0;

        /// <summary>
        ///     Gets the number of waits observed so far.
        /// </summary>
        internal int WaitCalls { get; private set; }

        /// <inheritdoc />
        public async Task WaitForInFlightAsync(CancellationToken cancellationToken = default)
        {
            WaitCalls++;
            await _onWait().ConfigureAwait(false);
        }
    }
}
