using LiteBus.Events;
using LiteBus.Events.Abstractions;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Dispatch.InProcess;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.OutboxIntegration;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Outbox.UnitTests.Saga;

/// <summary>
///     Verifies outbox saga integration: saga start without inbox, delayed wakeups, supersede and cancel
///     suppression, and completed-saga suppression.
/// </summary>
[Collection("Sequential")]
public sealed class SagaOutboxIntegrationTests : LiteBusTestBase
{
    /// <summary>
    ///     The contract name of the event that starts the test saga.
    /// </summary>
    private const string OrderContract = "tests.saga.order-placed";

    /// <summary>
    ///     The contract name of the event that completes the test saga.
    /// </summary>
    private const string CompleteContract = "tests.saga.complete";

    /// <summary>
    ///     The contract name of the scheduled wakeup event.
    /// </summary>
    private const string WakeupContract = "tests.saga.wakeup";

    /// <summary>
    ///     The contract name of the trigger event that only schedules a wakeup.
    /// </summary>
    private const string ScheduleTriggerContract = "tests.saga.schedule-trigger";

    /// <summary>
    ///     The saga definition identifier shared by the saga contracts.
    /// </summary>
    private const string SagaDefinitionId = "order-saga";

    /// <summary>
    ///     The saga correlation identifier used by the saga tests.
    /// </summary>
    private const string CorrelationId = "order-1";

    /// <summary>
    ///     Verifies that an outbox event starts a saga and persists its state with no inbox configured.
    /// </summary>
    [Fact]
    public async Task OutboxEvent_WhenSagaMapped_ShouldStartSagaWithoutInbox()
    {
        var composition = BuildComposition();

        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<OrderPlacedEvent>.From(
                    new OrderPlacedEvent(Guid.NewGuid()),
                    OutboxEnqueueMetadata.Immediate with
                    {
                        Trace = new MessageTrace.Correlated(CorrelationId)
                    }),
                CancellationToken.None)
            .ConfigureAwait(false);

        var result = await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        result.SucceededCount.Should().Be(1);
        composition.Delivered.Starts.Should().ContainSingle(start => start == CorrelationId);

        var loaded = await composition.SagaStore.LoadAsync<OrderSagaState>(
                new SagaCorrelation
                {
                    CorrelationId = CorrelationId,
                    SagaDefinitionId = SagaDefinitionId
                },
                CancellationToken.None)
            .ConfigureAwait(false);

        loaded.Should().NotBeNull();
        loaded!.State.AppliedCount.Should().Be(1);
    }

    /// <summary>
    ///     Verifies that a scheduled wakeup delivers only after its delay elapses.
    /// </summary>
    [Fact]
    public async Task ScheduledWakeup_WhenDelayHasNotElapsed_ShouldArriveOnlyAfterDelay()
    {
        var composition = BuildComposition(wakeupDelay: TimeSpan.FromHours(1));

        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<ScheduleTriggerEvent>.From(new ScheduleTriggerEvent()),
                CancellationToken.None)
            .ConfigureAwait(false);

        var first = await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        first.SucceededCount.Should().Be(1);
        composition.Delivered.Wakeups.Should().BeEmpty();

        var second = await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        second.SucceededCount.Should().Be(0);
        composition.Delivered.Wakeups.Should().BeEmpty();

        composition.Clock.Advance(TimeSpan.FromMinutes(61));

        var third = await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        third.SucceededCount.Should().Be(1);
        composition.Delivered.Wakeups.Should().ContainSingle(label => label == "wakeup-1");
    }

    /// <summary>
    ///     Verifies that scheduling a key again supersedes the pending wakeup, even through a fresh scheduler instance.
    /// </summary>
    [Fact]
    public async Task ScheduledWakeup_WhenKeySuperseded_ShouldDeliverOnlyReplacement()
    {
        var composition = BuildComposition(wakeupDelay: TimeSpan.FromHours(1));

        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<ScheduleTriggerEvent>.From(new ScheduleTriggerEvent()),
                CancellationToken.None)
            .ConfigureAwait(false);
        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        var freshScheduler = new SagaScheduler(
            composition.Outbox,
            composition.Provider.GetRequiredService<IOutboxMessageQuery>(),
            composition.Provider.GetRequiredService<IOutboxPurgeStore>());

        await freshScheduler.ScheduleAfterAsync(
                new SagaWakeupEvent("wakeup-2"),
                TimeSpan.FromHours(2),
                "wakeup-key",
                CancellationToken.None)
            .ConfigureAwait(false);

        composition.Clock.Advance(TimeSpan.FromMinutes(61));
        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        composition.Delivered.Wakeups.Should().BeEmpty();

        composition.Clock.Advance(TimeSpan.FromMinutes(61));
        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        composition.Delivered.Wakeups.Should().ContainSingle(label => label == "wakeup-2");
    }

    /// <summary>
    ///     Verifies that a cancelled key never delivers, and that cancelling an unknown key is a no-op.
    /// </summary>
    [Fact]
    public async Task ScheduledWakeup_WhenKeyCancelled_ShouldNeverDeliver()
    {
        var composition = BuildComposition(wakeupDelay: TimeSpan.FromHours(1));

        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<ScheduleTriggerEvent>.From(new ScheduleTriggerEvent()),
                CancellationToken.None)
            .ConfigureAwait(false);
        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        var freshScheduler = new SagaScheduler(
            composition.Outbox,
            composition.Provider.GetRequiredService<IOutboxMessageQuery>(),
            composition.Provider.GetRequiredService<IOutboxPurgeStore>());

        await freshScheduler.CancelScheduledAsync(
                "missing-key",
                CancellationToken.None)
            .ConfigureAwait(false);

        await freshScheduler.CancelScheduledAsync(
                "wakeup-key",
                CancellationToken.None)
            .ConfigureAwait(false);

        composition.Clock.Advance(TimeSpan.FromHours(2));
        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        composition.Delivered.Wakeups.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies that a wakeup for a completed saga never delivers and its envelope still completes as published.
    /// </summary>
    [Fact]
    public async Task ScheduledWakeup_WhenSagaCompleted_ShouldNeverDeliver()
    {
        var composition = BuildComposition(wakeupDelay: TimeSpan.FromHours(1));

        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<OrderPlacedEvent>.From(
                    new OrderPlacedEvent(Guid.NewGuid()),
                    OutboxEnqueueMetadata.Immediate with
                    {
                        Trace = new MessageTrace.Correlated(CorrelationId)
                    }),
                CancellationToken.None)
            .ConfigureAwait(false);
        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        await composition.Outbox.EnqueueAsync(
                OutboxEnqueueItem<CompleteSagaEvent>.From(
                    new CompleteSagaEvent(),
                    OutboxEnqueueMetadata.Immediate with
                    {
                        Trace = new MessageTrace.Correlated(CorrelationId)
                    }),
                CancellationToken.None)
            .ConfigureAwait(false);
        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        var completed = await composition.SagaStore.LoadAsync<OrderSagaState>(
                new SagaCorrelation
                {
                    CorrelationId = CorrelationId,
                    SagaDefinitionId = SagaDefinitionId
                },
                CancellationToken.None)
            .ConfigureAwait(false);

        completed.Should().NotBeNull();
        completed!.IsCompleted.Should().BeTrue();

        composition.Clock.Advance(TimeSpan.FromHours(2));
        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        composition.Delivered.Wakeups.Should().BeEmpty();
        composition.Store.GetAll(OutboxStatus.Failed, WakeupContract).Should().BeEmpty();
        composition.Store.GetAll(OutboxStatus.Published, WakeupContract).Should().ContainSingle();
    }

    /// <summary>
    ///     Verifies that rescheduling or cancelling a key the scheduler already tracked does not scan stored outbox rows.
    /// </summary>
    [Fact]
    public async Task ScheduleAndCancel_WhenKeyAlreadyTracked_ShouldNotScanStoredRows()
    {
        var composition = BuildComposition(wakeupDelay: TimeSpan.FromHours(1));
        var countingQuery = new CountingMessageQuery(composition.Provider.GetRequiredService<IOutboxMessageQuery>());
        var scheduler = new SagaScheduler(
            composition.Outbox,
            countingQuery,
            composition.Provider.GetRequiredService<IOutboxPurgeStore>());

        await scheduler.ScheduleAfterAsync(
                new SagaWakeupEvent("wakeup-1"),
                TimeSpan.FromHours(1),
                "fast-key",
                CancellationToken.None)
            .ConfigureAwait(false);

        countingQuery.QueryCount.Should().BeGreaterThan(0);
        var queriesAfterFirstSchedule = countingQuery.QueryCount;

        await scheduler.ScheduleAfterAsync(
                new SagaWakeupEvent("wakeup-2"),
                TimeSpan.FromHours(2),
                "fast-key",
                CancellationToken.None)
            .ConfigureAwait(false);

        countingQuery.QueryCount.Should().Be(queriesAfterFirstSchedule);

        await scheduler.ScheduleAfterAsync(
                new SagaWakeupEvent("cancelled-wakeup"),
                TimeSpan.FromHours(1),
                "cancel-key",
                CancellationToken.None)
            .ConfigureAwait(false);

        var queriesAfterCancelSchedule = countingQuery.QueryCount;

        await scheduler.CancelScheduledAsync("cancel-key", CancellationToken.None).ConfigureAwait(false);

        countingQuery.QueryCount.Should().Be(queriesAfterCancelSchedule);

        composition.Clock.Advance(TimeSpan.FromHours(3));
        await composition.Processor.ProcessPendingAsync(CancellationToken.None).ConfigureAwait(false);

        composition.Delivered.Wakeups.Should().ContainSingle(label => label == "wakeup-2");
    }

    /// <summary>
    ///     Verifies that a non-negative delay of zero delivers on the next processor pass.
    /// </summary>
    [Fact]
    public async Task ScheduleAfterAsync_WhenDelayIsZero_ShouldDeliverOnNextPass()
    {
        var composition = BuildComposition();

        await composition.Scheduler.ScheduleAfterAsync(
                new SagaWakeupEvent("immediate-wakeup"),
                TimeSpan.Zero,
                "immediate-key",
                CancellationToken.None)
            .ConfigureAwait(false);

        await composition.Processor.ProcessPendingAsync(CancellationToken.None)
            .ConfigureAwait(false);

        composition.Delivered.Wakeups.Should().ContainSingle(label => label == "immediate-wakeup");
    }

    /// <summary>
    ///     Verifies that a negative schedule delay is rejected.
    /// </summary>
    [Fact]
    public async Task ScheduleAfterAsync_WhenDelayIsNegative_ShouldThrow()
    {
        var composition = BuildComposition();

        var act = () => composition.Scheduler.ScheduleAfterAsync(
            new SagaWakeupEvent("late-wakeup"),
            TimeSpan.FromSeconds(-1),
            "late-key",
            CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies concurrent schedule calls for the same key serialize across awaits so the second call purges the
    ///     first wakeup and leaves only the replacement pending.
    /// </summary>
    [Fact]
    public async Task ScheduleAfterAsync_WhenConcurrentForSameKey_ShouldSerializeAndPurgeSupersededWakeup()
    {
        var composition = BuildComposition();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const string gateKey = "saga-schedule:concurrent-key";
        var blockingOutbox = new BlockingOutbox(
            composition.Outbox,
            idempotencyKey => string.Equals(idempotencyKey, gateKey, StringComparison.Ordinal),
            firstEntered,
            releaseFirst);
        var countingQuery = new CountingMessageQuery(composition.Provider.GetRequiredService<IOutboxMessageQuery>());
        var countingPurge = new CountingPurgeStore(composition.Provider.GetRequiredService<IOutboxPurgeStore>());
        var scheduler = new SagaScheduler(blockingOutbox, countingQuery, countingPurge);

        var firstTask = scheduler.ScheduleAfterAsync(
            new SagaWakeupEvent("wakeup-first"),
            TimeSpan.FromHours(1),
            "concurrent-key",
            CancellationToken.None);

        await firstEntered.Task.ConfigureAwait(false);

        var purgeCountBeforeSecond = countingPurge.PurgeCount;
        var secondTask = scheduler.ScheduleAfterAsync(
            new SagaWakeupEvent("wakeup-second"),
            TimeSpan.FromHours(2),
            "concurrent-key",
            CancellationToken.None);

        await Task.Yield();
        countingPurge.PurgeCount.Should().Be(purgeCountBeforeSecond);

        releaseFirst.SetResult();
        await Task.WhenAll(firstTask, secondTask).ConfigureAwait(false);

        countingQuery.QueryCount.Should().Be(1);
        countingPurge.PurgeCount.Should().Be(purgeCountBeforeSecond + 1);
        composition.Store.GetAll(OutboxStatus.Pending, WakeupContract).Should().ContainSingle();

        composition.Clock.Advance(TimeSpan.FromHours(3));
        await composition.Processor.ProcessPendingAsync(CancellationToken.None).ConfigureAwait(false);

        composition.Delivered.Wakeups.Should().ContainSingle(label => label == "wakeup-second");
    }

    /// <summary>
    ///     Verifies a concurrent cancel waits for an in-flight schedule on the same key and purges its wakeup.
    /// </summary>
    [Fact]
    public async Task ScheduleAndCancel_WhenConcurrentForSameKey_ShouldSerializeAndLeaveNoPendingWakeup()
    {
        var composition = BuildComposition();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const string gateKey = "saga-schedule:concurrent-cancel-key";
        var blockingOutbox = new BlockingOutbox(
            composition.Outbox,
            idempotencyKey => string.Equals(idempotencyKey, gateKey, StringComparison.Ordinal),
            firstEntered,
            releaseFirst);
        var countingPurge = new CountingPurgeStore(composition.Provider.GetRequiredService<IOutboxPurgeStore>());
        var scheduler = new SagaScheduler(
            blockingOutbox,
            composition.Provider.GetRequiredService<IOutboxMessageQuery>(),
            countingPurge);

        var scheduleTask = scheduler.ScheduleAfterAsync(
            new SagaWakeupEvent("wakeup-to-cancel"),
            TimeSpan.FromHours(1),
            "concurrent-cancel-key",
            CancellationToken.None);

        await firstEntered.Task.ConfigureAwait(false);

        var purgeCountBeforeCancel = countingPurge.PurgeCount;
        var cancelTask = scheduler.CancelScheduledAsync("concurrent-cancel-key", CancellationToken.None);

        await Task.Yield();
        countingPurge.PurgeCount.Should().Be(purgeCountBeforeCancel);

        releaseFirst.SetResult();
        await Task.WhenAll(scheduleTask, cancelTask).ConfigureAwait(false);

        composition.Store.GetAll(OutboxStatus.Pending, WakeupContract).Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies concurrent schedule calls for distinct keys do not block each other.
    /// </summary>
    [Fact]
    public async Task ScheduleAfterAsync_WhenConcurrentForDifferentKeys_ShouldNotBlockEachOther()
    {
        var composition = BuildComposition();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const string blockedKey = "saga-schedule:key-a";
        var blockingOutbox = new BlockingOutbox(
            composition.Outbox,
            idempotencyKey => string.Equals(idempotencyKey, blockedKey, StringComparison.Ordinal),
            firstEntered,
            releaseFirst);
        var scheduler = new SagaScheduler(
            blockingOutbox,
            composition.Provider.GetRequiredService<IOutboxMessageQuery>(),
            composition.Provider.GetRequiredService<IOutboxPurgeStore>());

        var firstTask = scheduler.ScheduleAfterAsync(
            new SagaWakeupEvent("wakeup-a"),
            TimeSpan.FromHours(1),
            "key-a",
            CancellationToken.None);

        await firstEntered.Task.ConfigureAwait(false);

        await scheduler.ScheduleAfterAsync(
                new SagaWakeupEvent("wakeup-b"),
                TimeSpan.FromHours(1),
                "key-b",
                CancellationToken.None)
            .ConfigureAwait(false);

        firstTask.IsCompleted.Should().BeFalse();

        releaseFirst.SetResult();
        await firstTask.ConfigureAwait(false);

        composition.Store.GetAll(OutboxStatus.Pending, WakeupContract).Should().HaveCount(2);
    }

    /// <summary>
    ///     Verifies a canceled waiter releases its per-key gate reference cleanly so later schedules succeed.
    /// </summary>
    [Fact]
    public async Task ScheduleAfterAsync_WhenWaitingCallerCanceled_ShouldAllowSubsequentSchedule()
    {
        var composition = BuildComposition();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const string gateKey = "saga-schedule:cancel-waiter-key";
        var blockingOutbox = new BlockingOutbox(
            composition.Outbox,
            idempotencyKey => string.Equals(idempotencyKey, gateKey, StringComparison.Ordinal),
            firstEntered,
            releaseFirst);
        var scheduler = new SagaScheduler(
            blockingOutbox,
            composition.Provider.GetRequiredService<IOutboxMessageQuery>(),
            composition.Provider.GetRequiredService<IOutboxPurgeStore>());

        var firstTask = scheduler.ScheduleAfterAsync(
            new SagaWakeupEvent("wakeup-1"),
            TimeSpan.FromHours(1),
            "cancel-waiter-key",
            CancellationToken.None);

        await firstEntered.Task.ConfigureAwait(false);

        using var cts = new CancellationTokenSource();
        var waitingTask = scheduler.ScheduleAfterAsync(
            new SagaWakeupEvent("wakeup-canceled"),
            TimeSpan.FromHours(1),
            "cancel-waiter-key",
            cts.Token);

        await cts.CancelAsync().ConfigureAwait(false);
        var act = () => waitingTask;
        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);

        releaseFirst.SetResult();
        await firstTask.ConfigureAwait(false);

        await scheduler.ScheduleAfterAsync(
                new SagaWakeupEvent("wakeup-final"),
                TimeSpan.FromHours(2),
                "cancel-waiter-key",
                CancellationToken.None)
            .ConfigureAwait(false);

        composition.Store.GetAll(OutboxStatus.Pending, WakeupContract).Should().ContainSingle();
    }

    /// <summary>
    ///     Verifies scheduling a wakeup carrying a tenant stamps the envelope tenant outside any ambient context and
    ///     falls back to the ambient tenant when the wakeup carries none.
    /// </summary>
    [Fact]
    public async Task ScheduleAfterAsync_WhenWakeupCarriesTenant_ShouldPreferWakeupTenantOverAmbient()
    {
        var composition = BuildComposition();

        AmbientExecutionContext.ResetForTesting();

        await composition.Scheduler.ScheduleAfterAsync(
                new SagaOrchestratorWakeup(SagaDefinitionId, "order-explicit", "tenant-wakeup"),
                TimeSpan.FromMinutes(10),
                "tenant-wakeup-key",
                CancellationToken.None)
            .ConfigureAwait(false);

        using (AmbientExecutionContext.CreateScope(new TestExecutionContext(ExecutionIdentity.ForTenant("tenant-ambient"))))
        {
            await composition.Scheduler.ScheduleAfterAsync(
                    new SagaOrchestratorWakeup(SagaDefinitionId, "order-ambient"),
                    TimeSpan.FromMinutes(10),
                    "tenant-ambient-key",
                    CancellationToken.None)
                .ConfigureAwait(false);
        }

        var envelopes = composition.Store.GetAll(OutboxStatus.Pending, SagaOrchestratorWakeup.ContractName);
        envelopes.Should().HaveCount(2);
        envelopes.Should().ContainSingle(envelope => envelope.TenantId == "tenant-wakeup");
        envelopes.Should().ContainSingle(envelope => envelope.TenantId == "tenant-ambient");
    }

    /// <summary>
    ///     Builds an isolated outbox composition with saga support and a manual clock.
    /// </summary>
    /// <param name="wakeupDelay">The delay the scheduled wakeup trigger uses.</param>
    /// <returns>The provider, services, clock, and recorders for one test.</returns>
    private static SagaOutboxComposition BuildComposition(TimeSpan? wakeupDelay = null)
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 6, 6, 8, 0, 0, TimeSpan.Zero));
        var delivered = new DeliveredEvents();
        var plan = new WakeupPlan
        {
            Delay = wakeupDelay ?? TimeSpan.FromHours(1),
            Key = "wakeup-key",
            Label = "wakeup-1"
        };

        var services = new ServiceCollection();
        services.AddSingleton(delivered);
        services.AddSingleton(plan);
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));

            registry.AddEvents(builder =>
            {
                builder.Register<OrderPlacedEvent>();
                builder.Register<CompleteSagaEvent>();
                builder.Register<SagaWakeupEvent>();
                builder.Register<ScheduleTriggerEvent>();
                builder.Register<StartSagaHandler>();
                builder.Register<CompleteSagaHandler>();
                builder.Register<WakeupHandler>();
                builder.Register<ScheduleTriggerHandler>();
            });

            registry.AddOutbox(outbox =>
            {
                outbox.Contracts.Register<OrderPlacedEvent>(OrderContract);
                outbox.Contracts.Register<CompleteSagaEvent>(CompleteContract);
                outbox.Contracts.Register<SagaWakeupEvent>(WakeupContract);
                outbox.Contracts.Register<ScheduleTriggerEvent>(ScheduleTriggerContract);

                outbox.UseProcessorOptions(new OutboxProcessorOptions
                {
                    BatchSize = 10,
                    LeaseOwner = "saga-outbox-tests",
                    DispatcherConcurrency = 1,
                    Retry = new RetryOptions { UseJitter = false }
                });

                outbox.UseInMemoryStorage(storage => storage.UseTimeProvider(clock));
                outbox.UseInProcessDispatch();
                outbox.EnableSaga(saga =>
                {
                    saga.MapState<OrderSagaState>(SagaDefinitionId);
                    saga.MapContract(OrderContract, SagaDefinitionId);
                    saga.MapContract(CompleteContract, SagaDefinitionId);
                    saga.MapContract(WakeupContract, SagaDefinitionId);
                    saga.UseInMemoryStorage();
                });
            });
        });

        var provider = services.BuildServiceProvider();

        return new SagaOutboxComposition(
            provider,
            provider.GetRequiredService<IOutboxProcessor>(),
            provider.GetRequiredService<IOutbox>(),
            provider.GetRequiredService<ISagaScheduler>(),
            provider.GetRequiredService<ISagaStore>(),
            provider.GetRequiredService<InMemoryOutboxStore>(),
            clock,
            delivered);
    }

    /// <summary>
    ///     The saga state tracked by the saga tests.
    /// </summary>
    private sealed class OrderSagaState
    {
        /// <summary>
        ///     Gets or sets the number of applied start events.
        /// </summary>
        public int AppliedCount { get; set; }
    }

    /// <summary>
    ///     Starts the test saga.
    /// </summary>
    /// <param name="OrderId">The order identifier.</param>
    private sealed record OrderPlacedEvent(Guid OrderId) : IEvent;

    /// <summary>
    ///     Completes the test saga.
    /// </summary>
    private sealed record CompleteSagaEvent : IEvent;

    /// <summary>
    ///     Resumes the test saga after a scheduled delay.
    /// </summary>
    /// <param name="Label">The label recorded when the wakeup delivers.</param>
    private sealed record SagaWakeupEvent(string Label) : IEvent;

    /// <summary>
    ///     Triggers a wakeup schedule without starting a saga.
    /// </summary>
    private sealed record ScheduleTriggerEvent : IEvent;

    /// <summary>
    ///     Records the saga deliveries observed by the saga tests.
    /// </summary>
    private sealed class DeliveredEvents
    {
        /// <summary>
        ///     Gets the saga correlations observed by the start handler.
        /// </summary>
        public List<string> Starts { get; } = [];

        /// <summary>
        ///     Gets the wakeup labels observed by the wakeup handler.
        /// </summary>
        public List<string> Wakeups { get; } = [];
    }

    /// <summary>
    ///     Carries the wakeup schedule configured for one test.
    /// </summary>
    private sealed class WakeupPlan
    {
        /// <summary>
        ///     Gets or sets the delay the trigger schedules.
        /// </summary>
        public TimeSpan Delay { get; set; }

        /// <summary>
        ///     Gets or sets the schedule key the trigger schedules.
        /// </summary>
        public string Key { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets the wakeup label the trigger schedules.
        /// </summary>
        public string Label { get; set; } = string.Empty;
    }

    /// <summary>
    ///     Starts the saga, records the start, and schedules the configured wakeup.
    /// </summary>
    private sealed class StartSagaHandler : IEventHandler<OrderPlacedEvent>
    {
        /// <summary>
        ///     The deliveries recorded by the test.
        /// </summary>
        private readonly DeliveredEvents _delivered;

        /// <summary>
        ///     The schedule configured for the test.
        /// </summary>
        private readonly WakeupPlan _plan;

        /// <summary>
        ///     The saga context of the active dispatch.
        /// </summary>
        private readonly ISagaContext _saga;

        /// <summary>
        ///     The scheduler used to schedule the wakeup.
        /// </summary>
        private readonly ISagaScheduler _scheduler;

        /// <summary>
        ///     Initializes a new instance of the <see cref="StartSagaHandler" /> class.
        /// </summary>
        /// <param name="saga">The saga context of the active dispatch.</param>
        /// <param name="scheduler">The scheduler used to schedule the wakeup.</param>
        /// <param name="delivered">The deliveries recorded by the test.</param>
        /// <param name="plan">The schedule configured for the test.</param>
        public StartSagaHandler(
            ISagaContext saga,
            ISagaScheduler scheduler,
            DeliveredEvents delivered,
            WakeupPlan plan)
        {
            _saga = saga;
            _scheduler = scheduler;
            _delivered = delivered;
            _plan = plan;
        }

        /// <inheritdoc />
        public async Task HandleAsync(OrderPlacedEvent message, CancellationToken cancellationToken = default)
        {
            var state = _saga.GetState<OrderSagaState>();
            state.AppliedCount++;
            _saga.SetState(state);

            _delivered.Starts.Add(_saga.Correlation?.CorrelationId ?? string.Empty);

            await _scheduler.ScheduleAfterAsync(
                    new SagaWakeupEvent(_plan.Label),
                    _plan.Delay,
                    _plan.Key,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Completes the saga for the dispatched correlation.
    /// </summary>
    private sealed class CompleteSagaHandler : IEventHandler<CompleteSagaEvent>
    {
        /// <summary>
        ///     The saga context of the active dispatch.
        /// </summary>
        private readonly ISagaContext _saga;

        /// <summary>
        ///     Initializes a new instance of the <see cref="CompleteSagaHandler" /> class.
        /// </summary>
        /// <param name="saga">The saga context of the active dispatch.</param>
        public CompleteSagaHandler(ISagaContext saga)
        {
            _saga = saga;
        }

        /// <inheritdoc />
        public Task HandleAsync(CompleteSagaEvent message, CancellationToken cancellationToken = default)
        {
            _saga.Complete();

            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Records the delivered wakeup labels.
    /// </summary>
    private sealed class WakeupHandler : IEventHandler<SagaWakeupEvent>
    {
        /// <summary>
        ///     The deliveries recorded by the test.
        /// </summary>
        private readonly DeliveredEvents _delivered;

        /// <summary>
        ///     Initializes a new instance of the <see cref="WakeupHandler" /> class.
        /// </summary>
        /// <param name="delivered">The deliveries recorded by the test.</param>
        public WakeupHandler(DeliveredEvents delivered)
        {
            _delivered = delivered;
        }

        /// <inheritdoc />
        public Task HandleAsync(SagaWakeupEvent message, CancellationToken cancellationToken = default)
        {
            _delivered.Wakeups.Add(message.Label);

            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///     Schedules the configured wakeup without touching saga state.
    /// </summary>
    private sealed class ScheduleTriggerHandler : IEventHandler<ScheduleTriggerEvent>
    {
        /// <summary>
        ///     The schedule configured for the test.
        /// </summary>
        private readonly WakeupPlan _plan;

        /// <summary>
        ///     The scheduler used to schedule the wakeup.
        /// </summary>
        private readonly ISagaScheduler _scheduler;

        /// <summary>
        ///     Initializes a new instance of the <see cref="ScheduleTriggerHandler" /> class.
        /// </summary>
        /// <param name="scheduler">The scheduler used to schedule the wakeup.</param>
        /// <param name="plan">The schedule configured for the test.</param>
        public ScheduleTriggerHandler(ISagaScheduler scheduler, WakeupPlan plan)
        {
            _scheduler = scheduler;
            _plan = plan;
        }

        /// <inheritdoc />
        public Task HandleAsync(ScheduleTriggerEvent message, CancellationToken cancellationToken = default)
        {
            return _scheduler.ScheduleAfterAsync(
                new SagaWakeupEvent(_plan.Label),
                _plan.Delay,
                _plan.Key,
                cancellationToken);
        }
    }

    /// <summary>
    ///     Outbox message query decorator that counts stored-row scans for scheduler tests.
    /// </summary>
    private sealed class CountingMessageQuery : IOutboxMessageQuery
    {
        /// <summary>
        ///     The wrapped message query.
        /// </summary>
        private readonly IOutboxMessageQuery _inner;

        /// <summary>
        ///     Initializes a new instance of the <see cref="CountingMessageQuery" /> class.
        /// </summary>
        /// <param name="inner">The wrapped message query.</param>
        public CountingMessageQuery(IOutboxMessageQuery inner)
        {
            _inner = inner;
        }

        /// <summary>
        ///     Gets the number of pages read through the wrapped query.
        /// </summary>
        public int QueryCount { get; private set; }

        /// <inheritdoc />
        public Task<OutboxMessagePage> QueryAsync(
            OutboxMessageFilter filter,
            OutboxMessagePageRequest pageRequest,
            CancellationToken cancellationToken = default)
        {
            QueryCount++;
            return _inner.QueryAsync(filter, pageRequest, cancellationToken);
        }
    }

    /// <summary>
    ///     Outbox purge store decorator that counts purge invocations for concurrency tests.
    /// </summary>
    private sealed class CountingPurgeStore : IOutboxPurgeStore
    {
        /// <summary>
        ///     The wrapped purge store.
        /// </summary>
        private readonly IOutboxPurgeStore _inner;

        /// <summary>
        ///     The number of purge calls observed.
        /// </summary>
        private int _purgeCount;

        /// <summary>
        ///     Initializes a new instance of the <see cref="CountingPurgeStore" /> class.
        /// </summary>
        /// <param name="inner">The wrapped purge store.</param>
        public CountingPurgeStore(IOutboxPurgeStore inner)
        {
            _inner = inner;
        }

        /// <summary>
        ///     Gets the number of purge invocations observed.
        /// </summary>
        public int PurgeCount => Volatile.Read(ref _purgeCount);

        /// <inheritdoc />
        public Task<int> PurgeAsync(OutboxMessageFilter filter, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _purgeCount);
            return _inner.PurgeAsync(filter, cancellationToken);
        }
    }

    /// <summary>
    ///     Outbox decorator that pauses the first matching enqueue call to expose concurrent scheduler calls.
    /// </summary>
    private sealed class BlockingOutbox : IOutbox
    {
        /// <summary>
        ///     The wrapped outbox writer.
        /// </summary>
        private readonly IOutbox _inner;

        /// <summary>
        ///     Selects the idempotency key whose first enqueue pauses.
        /// </summary>
        private readonly Func<string?, bool> _shouldPause;

        /// <summary>
        ///     Signaled when the first matching enqueue enters.
        /// </summary>
        private readonly TaskCompletionSource _entered;

        /// <summary>
        ///     Awaited before the first matching enqueue completes.
        /// </summary>
        private readonly TaskCompletionSource _release;

        /// <summary>
        ///     Tracks whether the single pause has already been consumed.
        /// </summary>
        private int _paused;

        /// <summary>
        ///     Initializes a new instance of the <see cref="BlockingOutbox" /> class.
        /// </summary>
        /// <param name="inner">The wrapped outbox writer.</param>
        /// <param name="shouldPause">Selects the idempotency key whose first enqueue pauses.</param>
        /// <param name="entered">Signaled when the matching enqueue enters.</param>
        /// <param name="release">Awaited before the matching enqueue delegates.</param>
        public BlockingOutbox(
            IOutbox inner,
            Func<string?, bool> shouldPause,
            TaskCompletionSource entered,
            TaskCompletionSource release)
        {
            _inner = inner;
            _shouldPause = shouldPause;
            _entered = entered;
            _release = release;
        }

        /// <inheritdoc />
        public async Task<OutboxReceipt<TEvent>> EnqueueAsync<TEvent>(
            OutboxEnqueueItem<TEvent> item,
            CancellationToken cancellationToken = default)
            where TEvent : notnull
        {
            var idempotencyKey = (item.Metadata.Idempotency as Idempotency.Keyed)?.Key;
            if (_shouldPause(idempotencyKey) && Interlocked.Exchange(ref _paused, 1) == 0)
            {
                _entered.TrySetResult();
                await _release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return await _inner.EnqueueAsync(item, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public Task<OutboxReceipt> EnqueueAsync(OutboxEnqueueItem item, CancellationToken cancellationToken = default)
        {
            return _inner.EnqueueAsync(item, cancellationToken);
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<OutboxReceipt>> EnqueueBatchAsync(
            IReadOnlyList<OutboxEnqueueItem> items,
            CancellationToken cancellationToken = default)
        {
            return _inner.EnqueueBatchAsync(items, cancellationToken);
        }
    }

    /// <summary>
    ///     Minimal execution context carrying an explicit execution identity for ambient tenant fallback tests.
    /// </summary>
    private sealed class TestExecutionContext : IExecutionContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="TestExecutionContext" /> class.
        /// </summary>
        /// <param name="identity">The identity exposed by the test context.</param>
        public TestExecutionContext(ExecutionIdentity identity)
        {
            Identity = identity;
        }

        /// <inheritdoc />
        public CancellationToken CancellationToken => CancellationToken.None;

        /// <inheritdoc />
        public DateTimeOffset HandledAt { get; } = DateTimeOffset.UnixEpoch;

        /// <inheritdoc />
        public ExecutionIdentity Identity { get; }

        /// <inheritdoc />
        public IDictionary<string, object> Items { get; } = new Dictionary<string, object>();

        /// <inheritdoc />
        public IHandleContextData Data { get; } = new HandleContextData();

        /// <inheritdoc />
        public IReadOnlyCollection<string> Tags { get; } = [];

        /// <inheritdoc />
        public object? MessageResult { get; set; }

        /// <inheritdoc />
        public bool PostHandlersSuppressed { get; private set; }

        /// <inheritdoc />
        public void SuppressPostHandlers()
        {
            PostHandlersSuppressed = true;
        }
    }

    /// <summary>
    ///     Carries the resolved services, clock, and recorders for one saga test.
    /// </summary>
    /// <param name="Provider">The built service provider.</param>
    /// <param name="Processor">The outbox processor that leases and dispatches stored messages.</param>
    /// <param name="Outbox">The writer used to enqueue test events.</param>
    /// <param name="Scheduler">The scheduler under test.</param>
    /// <param name="SagaStore">The saga store read to assert saga state.</param>
    /// <param name="Store">The in-memory outbox store read to assert envelope outcomes.</param>
    /// <param name="Clock">The manual clock that controls wakeup visibility.</param>
    /// <param name="Delivered">The deliveries recorded by the test.</param>
    private sealed record SagaOutboxComposition(
        ServiceProvider Provider,
        IOutboxProcessor Processor,
        IOutbox Outbox,
        ISagaScheduler Scheduler,
        ISagaStore SagaStore,
        InMemoryOutboxStore Store,
        ManualTimeProvider Clock,
        DeliveredEvents Delivered);
}

