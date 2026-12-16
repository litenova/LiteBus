using LiteBus.Outbox.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Messaging.Abstractions;
using LiteBus.Testing;

namespace LiteBus.Storage.Testing;

/// <summary>
///     Shared contract tests for outbox store implementations.
/// </summary>
public abstract class OutboxStoreContractTests
{
    /// <summary>
    ///     Builds a failure for a transition under test from error text alone.
    /// </summary>
    /// <param name="error">The error text to persist.</param>
    /// <returns>A failure stamped with the current time.</returns>
    protected static MessageFailure Failure(string error)
    {
        return MessageFailure.FromError(error, DateTimeOffset.UtcNow);
    }

    /// <summary>
    ///     Gets the UTC timestamp used as the baseline for lease and visibility assertions.
    /// </summary>
    protected virtual DateTimeOffset BaseTime { get; } = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>
    ///     Creates a store that implements the writer, lease, and state roles for one test run.
    /// </summary>
    /// <returns>The store contracts under test.</returns>
    protected abstract OutboxStoreContracts CreateStore();

    /// <summary>
    ///     Gets a value indicating whether the store under test orders leases by its own database clock.
    /// </summary>
    /// <remarks>
    ///     Stores with a database clock ignore the request timestamps and evaluate lease expiry against that clock, so
    ///     expiry tests must wait in real time. Stores without one honor the caller timestamp, so the same tests reclaim
    ///     with an advanced timestamp and no wait.
    /// </remarks>
    protected virtual bool UsesDatabaseClock => true;

    /// <summary>
    ///     The scheduling margin added past a lease expiry before a reclaim is attempted.
    /// </summary>
    private static readonly TimeSpan LeaseExpiryMargin = TimeSpan.FromMilliseconds(250);

    /// <summary>
    ///     Waits for a database clock to pass a lease expiry, plus a scheduling margin.
    /// </summary>
    /// <param name="leaseDuration">The lease duration that must elapse on the database clock.</param>
    /// <returns>A task that represents the asynchronous wait.</returns>
    private static async Task WaitForDatabaseClockLeaseExpiryAsync(TimeSpan leaseDuration)
    {
        await Task.Delay(leaseDuration.Add(LeaseExpiryMargin)).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies logical schema reads honor cancellation even when no database query is required.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task GetSchemaInfoAsync_WhenCancellationIsRequested_ShouldThrow()
    {
        var store = CreateStore();
        using var cancellationSource = new CancellationTokenSource();
        await cancellationSource.CancelAsync().ConfigureAwait(false);

        var read = () => store.Diagnostics.GetSchemaInfoAsync(cancellationSource.Token);

        await read.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies invalid lease inputs are rejected before a store can create an unusable lease.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_WhenRequestIsInvalid_ShouldRejectRequest()
    {
        var store = CreateStore();
        var request = new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = BaseTime,
            LeaseDuration = TimeSpan.FromMinutes(1)
        };

        var zeroBatch = () => store.Lease.LeasePendingAsync(request with { BatchSize = 0 });
        var blankOwner = () => store.Lease.LeasePendingAsync(request with { LeaseOwner = " " });
        var negativeDuration = () => store.Lease.LeasePendingAsync(
            request with { LeaseDuration = TimeSpan.FromSeconds(-1) });

        await zeroBatch.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
        await blankOwner.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
        await negativeDuration.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that cancellation requested before an append prevents any store mutation.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AddAsync_WhenCancellationIsRequested_ShouldNotStoreMessage()
    {
        var store = CreateStore();
        using var cancellationSource = new CancellationTokenSource();
        await cancellationSource.CancelAsync().ConfigureAwait(false);

        var append = () => store.Writer.EnqueueAsync(CreatePendingEnvelope(Guid.NewGuid(), BaseTime), cancellationSource.Token);

        await append.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);

        var counts = await store.Diagnostics.GetStatusCountsAsync().ConfigureAwait(false);
        counts.Values.Sum().Should().Be(0);
    }

    /// <summary>
    ///     Verifies that retry visibility delays subsequent lease attempts.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_ShouldRespectRetryVisibility()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;
        var visibleAfter = DateTimeOffset.UtcNow.AddMilliseconds(500);

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 5,
            LeaseOwner = "publisher-1",
            Now = now.AddSeconds(1),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();
        leased[0].Id.Should().Be(messageId);
        leased[0].Status.Should().Be(OutboxStatus.Publishing);
        leased[0].AttemptCount.Should().Be(1);

        await store.StateWriter.PersistAsync([leased[0].AsFailed(Failure("publisher unavailable"), visibleAfter)]).ConfigureAwait(false);

        await WaitUntilVisibleAsync(visibleAfter).ConfigureAwait(false);

        var visible = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 5,
            LeaseOwner = "publisher-2",
            Now = DateTimeOffset.UtcNow,
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        visible.Should().ContainSingle();
        visible[0].AttemptCount.Should().Be(2);

        await store.StateWriter.PersistAsync([visible[0].AsPublished(DateTimeOffset.UtcNow)]).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that duplicate idempotency keys return the original stored row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AddAsync_ShouldReturnExistingMessageForDuplicateIdempotencyKey()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;
        const string idempotencyKey = "order-submitted-1";

        var firstResult = await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now) with
        {
            IdempotencyKey = idempotencyKey
        }).ConfigureAwait(false);

        var first = firstResult.Envelope;
        var duplicate = await store.Writer.EnqueueAsync(first with
        {
            Id = Guid.NewGuid(),
            Payload = "{\"orderId\":\"2\"}"
        }).ConfigureAwait(false);

        firstResult.Outcome.Should().Be(OutboxEnqueueOutcome.Enqueued);
        duplicate.Outcome.Should().Be(OutboxEnqueueOutcome.AlreadyEnqueued);
        duplicate.Envelope.Id.Should().Be(first.Id);
        duplicate.Envelope.Payload.Should().Be(first.Payload);
        duplicate.Envelope.IdempotencyKey.Should().Be(idempotencyKey);
    }

    /// <summary>
    ///     Verifies that a tenant-scoped lease request does not claim rows owned by another tenant.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_WhenTenantFilterDoesNotMatchStoredTenant_ShouldNotLeaseRow()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now) with
        {
            TenantId = "tenant-b",
            IdempotencyKey = "tenant-b-outbox"
        }).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 5,
            LeaseOwner = "publisher-a",
            Now = now.AddSeconds(1),
            LeaseDuration = TimeSpan.FromMinutes(1),
            TenantId = "tenant-a"
        }).ConfigureAwait(false);

        leased.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies that a tenant-scoped lease request claims a message stored for that tenant.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_WhenTenantFilterMatchesStoredTenant_ShouldLeaseRow()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now) with
        {
            TenantId = "tenant-a",
            IdempotencyKey = "tenant-a-outbox"
        }).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 5,
            LeaseOwner = "publisher-a",
            Now = now.AddSeconds(1),
            LeaseDuration = TimeSpan.FromMinutes(1),
            TenantId = "tenant-a"
        }).ConfigureAwait(false);

        leased.Should().ContainSingle().Which.Id.Should().Be(messageId);
    }

    /// <summary>
    ///     Verifies that a per-tenant lease cap limits each tenant share of one batch while other tenants are leased.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_WhenMaxPerTenantIsSet_ShouldCapEachTenantShareOfOneBatch()
    {
        var store = CreateStore();
        var now = BaseTime;
        Guid[] busyTenantIds =
        [
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid()
        ];
        Guid[] quietTenantIds =
        [
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid()
        ];

        for (var index = 0; index < busyTenantIds.Length; index++)
        {
            await store.Writer.EnqueueAsync(CreatePendingEnvelope(busyTenantIds[index], now.AddSeconds(index)) with
            {
                TenantId = "tenant-busy"
            }).ConfigureAwait(false);
        }

        for (var index = 0; index < quietTenantIds.Length; index++)
        {
            await store.Writer.EnqueueAsync(
                CreatePendingEnvelope(quietTenantIds[index], now.AddSeconds(busyTenantIds.Length + index)) with
                {
                    TenantId = "tenant-quiet"
                }).ConfigureAwait(false);
        }

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 6,
            LeaseOwner = "publisher-1",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5),
            MaxPerTenant = 2
        }).ConfigureAwait(false);

        leased.Should().HaveCount(4);
        leased.Count(envelope => envelope.TenantId == "tenant-busy").Should().Be(2);
        leased.Count(envelope => envelope.TenantId == "tenant-quiet").Should().Be(2);
        leased.Where(envelope => envelope.TenantId == "tenant-busy").Select(envelope => envelope.Id)
            .Should().BeEquivalentTo([busyTenantIds[0], busyTenantIds[1]]);
        leased.Where(envelope => envelope.TenantId == "tenant-quiet").Select(envelope => envelope.Id)
            .Should().BeEquivalentTo([quietTenantIds[0], quietTenantIds[1]]);

        var remaining = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 6,
            LeaseOwner = "publisher-2",
            Now = now.AddMinutes(2),
            LeaseDuration = TimeSpan.FromMinutes(5),
            MaxPerTenant = 2
        }).ConfigureAwait(false);

        remaining.Should().HaveCount(4);
        remaining.Count(envelope => envelope.TenantId == "tenant-busy").Should().Be(2);
        remaining.Count(envelope => envelope.TenantId == "tenant-quiet").Should().Be(2);
        remaining.Where(envelope => envelope.TenantId == "tenant-busy").Select(envelope => envelope.Id)
            .Should().BeEquivalentTo([busyTenantIds[2], busyTenantIds[3]]);
        remaining.Where(envelope => envelope.TenantId == "tenant-quiet").Select(envelope => envelope.Id)
            .Should().BeEquivalentTo([quietTenantIds[2], quietTenantIds[3]]);
    }

    /// <summary>
    ///     Verifies that unscoped envelopes share one per-tenant lease cap.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_WhenMaxPerTenantIsSet_ShouldCountUnscopedEnvelopesAsOneTenant()
    {
        var store = CreateStore();
        var now = BaseTime;
        var firstUnscopedId = Guid.NewGuid();
        var secondUnscopedId = Guid.NewGuid();
        var scopedId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(firstUnscopedId, now) with { TenantId = null }).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(secondUnscopedId, now.AddSeconds(1)) with { TenantId = null }).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(scopedId, now.AddSeconds(2)) with { TenantId = "tenant-a" }).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5),
            MaxPerTenant = 1
        }).ConfigureAwait(false);

        leased.Should().HaveCount(2);
        leased.Where(envelope => string.IsNullOrEmpty(envelope.TenantId))
            .Should().ContainSingle().Which.Id.Should().Be(firstUnscopedId);
        leased.Where(envelope => envelope.TenantId == "tenant-a")
            .Should().ContainSingle().Which.Id.Should().Be(scopedId);
    }

    /// <summary>
    ///     Verifies that a tenant-scoped message query excludes rows stored for another tenant.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task QueryAsync_WhenTenantFilterDoesNotMatchStoredTenant_ShouldExcludeOtherTenantRows()
    {
        var store = CreateStore();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(Guid.NewGuid(), now) with
        {
            TenantId = "tenant-a",
            IdempotencyKey = "tenant-a-outbox"
        }).ConfigureAwait(false);

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(Guid.NewGuid(), now.AddSeconds(1)) with
        {
            TenantId = "tenant-b",
            IdempotencyKey = "tenant-b-outbox"
        }).ConfigureAwait(false);

        var tenantAPage = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { TenantId = "tenant-a" },
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        tenantAPage.Items.Should().ContainSingle();
        tenantAPage.Items[0].TenantId.Should().Be("tenant-a");
    }

    /// <summary>
    ///     Verifies that duplicate message identifiers return the original stored row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AddAsync_ShouldReturnExistingMessageWhenMessageIdAlreadyExists()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        var first = await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);
        var duplicate = await store.Writer.EnqueueAsync(
            first.Envelope with { Payload = "{\"orderId\":\"2\"}" }).ConfigureAwait(false);

        first.Outcome.Should().Be(OutboxEnqueueOutcome.Enqueued);
        duplicate.Outcome.Should().Be(OutboxEnqueueOutcome.AlreadyEnqueued);
        duplicate.Envelope.Id.Should().Be(first.Envelope.Id);
        duplicate.Envelope.Payload.Should().Be(first.Envelope.Payload);
    }

    /// <summary>
    ///     Verifies that optional metadata fields are persisted on append.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AddAsync_ShouldPersistTopicMetadataAndVisibleAfter()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var visibleAfter = BaseTime.AddHours(3);

        var stored = await store.Writer.EnqueueAsync(new OutboxEnvelope
        {
            Id = messageId,
            ContractName = "tests.events.submitted",
            ContractVersion = 1,
            Payload = "{\"orderId\":\"1\"}",
            Topic = "orders",
            CreatedAt = BaseTime,
            VisibleAfter = visibleAfter,
            Status = OutboxStatus.Pending,
            AttemptCount = 0,
            CorrelationId = "correlation-1",
            CausationId = "causation-1",
            TenantId = "tenant-1",
            TraceContext = "{\"traceparent\":\"00-def\"}"
        }).ConfigureAwait(false);

        stored.Outcome.Should().Be(OutboxEnqueueOutcome.Enqueued);
        stored.Envelope.Topic.Should().Be("orders");
        stored.Envelope.VisibleAfter.Should().Be(visibleAfter);
        stored.Envelope.CorrelationId.Should().Be("correlation-1");
        stored.Envelope.TraceContext.Should().Be("{\"traceparent\":\"00-def\"}");
    }

    /// <summary>
    ///     Verifies that batch append preserves input order and reports new rows.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AddBatchAsync_ShouldReturnResultsInInputOrder()
    {
        var store = CreateStore();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();

        var results = await store.Writer.AddBatchAsync([
            CreatePendingEnvelope(firstId, BaseTime),
            CreatePendingEnvelope(secondId, BaseTime.AddSeconds(1))
        ]).ConfigureAwait(false);

        results.Should().HaveCount(2);
        results[0].Envelope.Id.Should().Be(firstId);
        results[1].Envelope.Id.Should().Be(secondId);
        results.Select(result => result.Outcome).Should()
            .OnlyContain(outcome => outcome == OutboxEnqueueOutcome.Enqueued);
    }

    /// <summary>
    ///     Verifies that a repeated message identifier within one batch reports the later slot as an existing row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AddBatchAsync_RepeatedMessageIdWithinBatch_ShouldReportExistingOutcome()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var first = CreatePendingEnvelope(messageId, BaseTime) with { IdempotencyKey = null };

        var results = await store.Writer.AddBatchAsync([
            first,
            first with { Payload = "{\"changed\":true}" }
        ]).ConfigureAwait(false);

        results.Should().HaveCount(2);
        results[0].Outcome.Should().Be(OutboxEnqueueOutcome.Enqueued);
        results[1].Outcome.Should().Be(OutboxEnqueueOutcome.AlreadyEnqueued);
        results[1].Envelope.Payload.Should().Be(first.Payload);
    }

    /// <summary>
    ///     Verifies that future visibility timestamps prevent leasing.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_WhenVisibleAfterInFuture_ShouldNotLeaseMessage()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now) with
        {
            VisibleAfter = now.AddHours(2)
        }).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 5,
            LeaseOwner = "publisher-1",
            Now = now.AddMinutes(30),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        leased.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies that leasing orders by creation time and respects batch size.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_ShouldOrderByCreatedAtAndRespectBatchSize()
    {
        var store = CreateStore();
        var now = BaseTime;
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var thirdId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(firstId, now)).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(secondId, now.AddSeconds(1))).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(thirdId, now.AddSeconds(2))).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 2,
            LeaseOwner = "publisher-1",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leased.Should().HaveCount(2);
        leased[0].Id.Should().Be(firstId);
        leased[1].Id.Should().Be(secondId);
    }

    /// <summary>
    ///     Verifies that failed messages record retry visibility and error text.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task MarkFailedAsync_ShouldSetFailedStateAndVisibleAfter()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;
        var visibleAfter = now.AddMinutes(15);

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();

        await store.StateWriter.PersistAsync([leased[0].AsFailed(Failure("broker down"), visibleAfter)]).ConfigureAwait(false);

        var stored = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageId = messageId },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        stored.Items.Should().ContainSingle();
        stored.Items[0].Status.Should().Be(OutboxStatus.Failed);
        stored.Items[0].VisibleAfter.Should().Be(visibleAfter);
        stored.Items[0].LastError.Should().Be("broker down");
    }

    /// <summary>
    ///     Verifies that the operational forensics an operator dashboard reads are persisted and read back by every
    ///     store adapter.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    /// <remarks>
    ///     These columns existed in the schema and were validated at boot before anything wrote them, so a dead-letter
    ///     listing that queried them read nulls forever. This test is what stops that from being true again.
    /// </remarks>
    [SkippableFact]
    public async Task PersistAsync_ShouldRecordOperationalFieldsOnDeadLetter()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();
        leased[0].LastAttemptedAt.Should().NotBeNull();

        var failure = MessageFailure.From(new TimeoutException("broker down"), now);

        // Left immediately visible so the second lease does not have to wait out a retry window; this test is about
        // what the columns record, not about visibility scheduling.
        await store.StateWriter.PersistAsync([leased[0].AsFailed(failure)]).ConfigureAwait(false);

        var afterFailure = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageId = messageId },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        afterFailure.Items[0].ErrorType.Should().Be(typeof(TimeoutException).FullName);
        afterFailure.Items[0].FirstFailedAt.Should().NotBeNull();
        afterFailure.Items[0].LastLeaseOwner.Should().Be("publisher-1");
        afterFailure.Items[0].DeadLetteredAt.Should().BeNull();

        var released = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-2",
            Now = now.AddMinutes(10),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        released.Should().ContainSingle();

        var giveUp = MessageFailure.From(new InvalidOperationException("poison"), now.AddMinutes(10));

        await store.StateWriter.PersistAsync([released[0].AsDeadLettered(giveUp)]).ConfigureAwait(false);

        var afterDeadLetter = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageId = messageId },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        afterDeadLetter.Items[0].Status.Should().Be(OutboxStatus.DeadLettered);
        afterDeadLetter.Items[0].DeadLetteredAt.Should().NotBeNull();
        afterDeadLetter.Items[0].ErrorType.Should().Be(typeof(InvalidOperationException).FullName);
        afterDeadLetter.Items[0].LastLeaseOwner.Should().Be("publisher-2");

        // The first failure keeps naming the first failure, not the most recent one.
        afterDeadLetter.Items[0].FirstFailedAt.Should().Be(afterFailure.Items[0].FirstFailedAt);
    }

    /// <summary>
    ///     Verifies that dead-lettered messages are not leased again.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task MoveToDeadLetterAsync_ShouldSetDeadLetteredStatus()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        await store.StateWriter.PersistAsync([leased[0].AsDeadLettered(Failure("poison message"))]).ConfigureAwait(false);

        var afterDeadLetter = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 5,
            LeaseOwner = "publisher-2",
            Now = now.AddHours(1),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        afterDeadLetter.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies that expired publishing leases can be reclaimed.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_WhenLeaseExpires_ShouldReclaimPublishingMessage()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;
        var leaseDuration = TimeSpan.FromMilliseconds(200);

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var staleLease = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher",
            Now = now,
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);

        staleLease.Should().ContainSingle();

        DateTimeOffset reclaimNow;
        if (UsesDatabaseClock)
        {
            await WaitForDatabaseClockLeaseExpiryAsync(leaseDuration).ConfigureAwait(false);
            reclaimNow = DateTimeOffset.UtcNow;
        }
        else
        {
            reclaimNow = now.Add(leaseDuration).Add(LeaseExpiryMargin);
        }

        var reclaimed = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher",
            Now = reclaimNow,
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        reclaimed.Should().ContainSingle();
        reclaimed[0].LeaseOwner.Should().Be("publisher");
        reclaimed[0].AttemptCount.Should().Be(2);
        reclaimed[0].LeaseGeneration.Should().Be(staleLease[0].LeaseGeneration + 1);

        var stalePersist = await store.StateWriter.PersistAsync([staleLease[0].AsPublished(DateTimeOffset.UtcNow)]).ConfigureAwait(false);
        stalePersist.AppliedCount.Should().Be(0);

        var currentPersist = await store.StateWriter.PersistAsync([reclaimed[0].AsPublished(DateTimeOffset.UtcNow)]).ConfigureAwait(false);
        currentPersist.AppliedCount.Should().Be(1);
    }

    /// <summary>
    ///     Verifies that only the active outbox lease owner can renew a lease.
    /// </summary>
    /// <returns>A task that completes when the check finishes.</returns>
    [SkippableFact]
    public async Task RenewLeaseAsync_ShouldRequireActiveLeaseOwner()
    {
        var store = CreateStore();
        var now = BaseTime;
        var messageId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);
        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-a",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();
        var renewed = await store.Lease.RenewLeaseAsync(
            new LeaseRenewalRequest(
                messageId,
                "publisher-a",
                leased[0].LeaseGeneration,
                TimeSpan.FromMinutes(1),
                now.AddMinutes(2))).ConfigureAwait(false);
        var rejected = await store.Lease.RenewLeaseAsync(
            new LeaseRenewalRequest(
                messageId,
                "publisher-b",
                leased[0].LeaseGeneration,
                TimeSpan.FromMinutes(2),
                now.AddMinutes(3))).ConfigureAwait(false);
        var staleGeneration = await store.Lease.RenewLeaseAsync(
            new LeaseRenewalRequest(
                messageId,
                "publisher-a",
                leased[0].LeaseGeneration - 1,
                TimeSpan.FromMinutes(3),
                now.AddMinutes(4))).ConfigureAwait(false);

        renewed.Should().BeTrue();
        rejected.Should().BeFalse();
        staleGeneration.Should().BeFalse();
    }

    /// <summary>
    ///     Verifies that concurrent lease attempts claim disjoint message sets.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_ConcurrentPublishers_ShouldLeaseDisjointMessages()
    {
        await AssertConcurrentLeasesAreDisjointAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that concurrent lease attempts claim disjoint message sets.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    protected async virtual Task AssertConcurrentLeasesAreDisjointAsync()
    {
        var store = CreateStore();
        var now = BaseTime;

        for (var index = 0; index < 6; index++)
        {
            await store.Writer.EnqueueAsync(CreatePendingEnvelope(Guid.NewGuid(), now.AddSeconds(index))).ConfigureAwait(false);
        }

        var request = new OutboxLeaseRequest
        {
            BatchSize = 3,
            LeaseOwner = "publisher",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        };

        var firstBatchTask = store.Lease.LeasePendingAsync(request with { LeaseOwner = "publisher-a" });
        var secondBatchTask = store.Lease.LeasePendingAsync(request with { LeaseOwner = "publisher-b" });
        await Task.WhenAll(firstBatchTask, secondBatchTask).ConfigureAwait(false);
        var firstBatch = await firstBatchTask.ConfigureAwait(false);
        var secondBatch = await secondBatchTask.ConfigureAwait(false);

        var leasedIds = firstBatch.Select(message => message.Id)
            .Concat(secondBatch.Select(message => message.Id))
            .ToArray();

        leasedIds.Should().HaveCount(6);
        leasedIds.Should().OnlyHaveUniqueItems();
    }

    /// <summary>
    ///     Verifies that status counts reflect stored messages grouped by status.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task GetStatusCountsAsync_ShouldGroupByStatus()
    {
        var store = CreateStore();
        var pendingId = Guid.NewGuid();
        var publishedId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(pendingId, now)).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(publishedId, now.AddSeconds(1))).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = now.AddSeconds(2),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        await store.StateWriter.PersistAsync([leased[0].AsPublished(DateTimeOffset.UtcNow)]).ConfigureAwait(false);

        var counts = await store.Diagnostics.GetStatusCountsAsync().ConfigureAwait(false);

        counts[OutboxStatus.Pending].Should().Be(1);
        counts[OutboxStatus.Published].Should().Be(1);
    }

    /// <summary>
    ///     Verifies an empty failure summary when no message is failing.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task GetFailureSummaryAsync_WhenNothingIsFailing_ShouldReturnEmpty()
    {
        var store = CreateStore();
        var now = BaseTime;
        var publishedId = Guid.NewGuid();
        var pendingId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(publishedId, now)).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(pendingId, now.AddSeconds(1))).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = now.AddSeconds(2),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();
        leased[0].Id.Should().Be(publishedId);

        await store.StateWriter.PersistAsync([leased[0].AsPublished(DateTimeOffset.UtcNow)]).ConfigureAwait(false);

        var summary = await store.Diagnostics.GetFailureSummaryAsync().ConfigureAwait(false);

        summary.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies failure summaries group failing messages by contract with per-status counts.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task GetFailureSummaryAsync_WithFailedAndDeadLetteredContracts_ShouldGroupCountsByContract()
    {
        var store = CreateStore();
        var now = BaseTime;

        await FailOneAsync(
            store,
            CreatePendingEnvelope(Guid.NewGuid(), now) with
            {
                ContractName = "tests.events.orders",
                TenantId = "failure-orders-1"
            },
            now.AddMinutes(1),
            "orders-error-1",
            false).ConfigureAwait(false);

        await FailOneAsync(
            store,
            CreatePendingEnvelope(Guid.NewGuid(), now.AddSeconds(1)) with
            {
                ContractName = "tests.events.orders",
                TenantId = "failure-orders-2"
            },
            now.AddMinutes(2),
            "orders-error-2",
            false).ConfigureAwait(false);

        await SeparateLeaseTimestampsAsync().ConfigureAwait(false);

        await FailOneAsync(
            store,
            CreatePendingEnvelope(Guid.NewGuid(), now.AddSeconds(2)) with
            {
                ContractName = "tests.events.payments",
                ContractVersion = 2,
                TenantId = "failure-payments-1"
            },
            now.AddMinutes(3),
            "payments-error",
            true).ConfigureAwait(false);

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(Guid.NewGuid(), now.AddSeconds(3))).ConfigureAwait(false);

        var summary = await store.Diagnostics.GetFailureSummaryAsync().ConfigureAwait(false);

        summary.Should().HaveCount(2);

        var payments = summary[0];
        payments.ContractName.Should().Be("tests.events.payments");
        payments.ContractVersion.Should().Be(2);
        payments.FailedCount.Should().Be(0);
        payments.DeadLetteredCount.Should().Be(1);
        payments.LastError.Should().Be("payments-error");
        payments.LastFailedAt.Should().NotBeNull();

        var orders = summary[1];
        orders.ContractName.Should().Be("tests.events.orders");
        orders.ContractVersion.Should().Be(1);
        orders.FailedCount.Should().Be(2);
        orders.DeadLetteredCount.Should().Be(0);
        orders.LastFailedAt.Should().NotBeNull();

        payments.LastFailedAt!.Value.Should().BeAfter(orders.LastFailedAt!.Value);
    }

    /// <summary>
    ///     Verifies a failure summary reports the error of the most recently attempted message.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task GetFailureSummaryAsync_WithTwoFailuresForOneContract_ShouldReportMostRecentError()
    {
        var store = CreateStore();
        var now = BaseTime;
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();

        await FailOneAsync(
            store,
            CreatePendingEnvelope(firstId, now) with
            {
                ContractName = "tests.events.flaky",
                TenantId = "failure-flaky-1"
            },
            now.AddMinutes(1),
            "first-error",
            false).ConfigureAwait(false);

        await SeparateLeaseTimestampsAsync().ConfigureAwait(false);

        await FailOneAsync(
            store,
            CreatePendingEnvelope(secondId, now.AddSeconds(1)) with
            {
                ContractName = "tests.events.flaky",
                TenantId = "failure-flaky-2"
            },
            now.AddMinutes(2),
            "second-error",
            false).ConfigureAwait(false);

        var summary = await store.Diagnostics.GetFailureSummaryAsync().ConfigureAwait(false);

        summary.Should().ContainSingle();

        var row = summary[0];
        row.ContractName.Should().Be("tests.events.flaky");
        row.ContractVersion.Should().Be(1);
        row.FailedCount.Should().Be(2);
        row.DeadLetteredCount.Should().Be(0);
        row.LastError.Should().Be("second-error");
        row.LastErrorType.Should().BeNull();

        var second = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageId = secondId },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        second.Items.Should().ContainSingle();
        row.LastFailedAt.Should().Be(second.Items[0].LastAttemptedAt);
    }

    /// <summary>
    ///     Verifies that only one terminal persist succeeds when competing writers use different lease owners.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task PersistAsync_WhenCompetingLeaseOwnersPersistConcurrently_ShouldApplyExactlyOnce()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-a",
            Now = now.AddSeconds(1),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();
        var publishing = leased[0];

        var winner = publishing.AsPublished(DateTimeOffset.UtcNow);
        var stale = publishing with { LeaseOwner = "publisher-b" };
        stale = stale.AsPublished(DateTimeOffset.UtcNow);

        var firstPersist = store.StateWriter.PersistAsync([winner]);
        var secondPersist = store.StateWriter.PersistAsync([stale]);
        await Task.WhenAll(firstPersist, secondPersist).ConfigureAwait(false);

        var firstResult = await firstPersist.ConfigureAwait(false);
        var secondResult = await secondPersist.ConfigureAwait(false);

        (firstResult.AppliedCount + secondResult.AppliedCount).Should().Be(1);
    }

    /// <summary>
    ///     Verifies that dead-letter replay returns messages to the pending queue.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RequeueDeadLetterAsync_ShouldReturnMessageToPending()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        await store.StateWriter.PersistAsync([leased[0].AsDeadLettered(Failure("manual replay"))]).ConfigureAwait(false);

        await store.DeadLetterStore.RequeueAsync(messageId).ConfigureAwait(false);

        var requeued = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-2",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        requeued.Should().ContainSingle();
        requeued[0].Id.Should().Be(messageId);
        requeued[0].Status.Should().Be(OutboxStatus.Publishing);
    }

    /// <summary>
    ///     Verifies that an empty batch is a successful no-op for every batch-oriented store role.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task EmptyBatchOperations_ShouldReturnEmptyResults()
    {
        var store = CreateStore();

        var appended = await store.Writer.AddBatchAsync([]).ConfigureAwait(false);
        var persisted = await store.StateWriter.PersistAsync([]).ConfigureAwait(false);
        var requeued = await store.DeadLetterStore.RequeueAsync([]).ConfigureAwait(false);

        appended.Should().BeEmpty();
        persisted.AppliedCount.Should().Be(0);
        persisted.SkippedCount.Should().Be(0);
        requeued.Requested.Should().Be(0);
        requeued.Requeued.Should().Be(0);
    }

    /// <summary>
    ///     Verifies one persist batch can apply multiple rows for every terminal outbox status.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task PersistAsync_WithMixedTerminalBatch_ShouldApplyEveryTransition()
    {
        var store = CreateStore();
        var now = BaseTime;
        var source = Enumerable.Range(0, 6)
            .Select(index => CreatePendingEnvelope(Guid.NewGuid(), now.AddMilliseconds(index)))
            .ToArray();

        await store.Writer.AddBatchAsync(source).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = source.Length,
            LeaseOwner = "mixed-publisher",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leased.Should().HaveCount(source.Length);
        var terminal = new[]
        {
            leased[0].AsPublished(now),
            leased[1].AsPublished(now.AddSeconds(1)),
            leased[2].AsFailed(Failure("temporary-1"), now.AddMinutes(5)),
            leased[3].AsFailed(Failure("temporary-2"), now.AddMinutes(5)),
            leased[4].AsDeadLettered(Failure("poison-1")),
            leased[5].AsDeadLettered(Failure("poison-2"))
        };

        var result = await store.StateWriter.PersistAsync(terminal).ConfigureAwait(false);
        var page = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageIds = source.Select(envelope => envelope.Id).ToArray() },
            new OutboxMessagePageRequest { PageSize = source.Length }).ConfigureAwait(false);

        result.AppliedCount.Should().Be(source.Length);
        result.SkippedCount.Should().Be(0);
        page.Items.Should().HaveCount(source.Length);
        page.Items.Count(envelope => envelope.Status == OutboxStatus.Published).Should().Be(2);
        page.Items.Count(envelope => envelope.Status == OutboxStatus.Failed).Should().Be(2);
        page.Items.Count(envelope => envelope.Status == OutboxStatus.DeadLettered).Should().Be(2);
    }

    /// <summary>
    ///     Verifies that batch dead-letter replay reports both requested and updated rows.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RequeueDeadLetterAsync_WithMultipleIds_ShouldRequeueEveryMatchingRow()
    {
        var store = CreateStore();
        var now = BaseTime;
        var source = new[]
        {
            CreatePendingEnvelope(Guid.NewGuid(), now),
            CreatePendingEnvelope(Guid.NewGuid(), now.AddMilliseconds(1))
        };

        await store.Writer.AddBatchAsync(source).ConfigureAwait(false);
        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = source.Length,
            LeaseOwner = "requeue-publisher",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        await store.StateWriter.PersistAsync(
            leased.Select(envelope => envelope.AsDeadLettered(Failure("manual replay"))).ToArray()).ConfigureAwait(false);

        var result = await store.DeadLetterStore.RequeueAsync(
            source.Select(envelope => envelope.Id.ToString("D")).ToArray()).ConfigureAwait(false);

        result.Requested.Should().Be(source.Length);
        result.Requeued.Should().Be(source.Length);
    }

    /// <summary>
    ///     Verifies that replay, query, and purge accept more message ids than SQL Server allows command parameters.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    /// <remarks>
    ///     EF Core 10 sends a list as one parameter per element by default, and SQL Server rejects more than 2,100.
    /// </remarks>
    [SkippableFact]
    public async Task MessageIdLists_LargerThanSqlServerParameterLimit_ShouldMatchStoredRows()
    {
        var store = CreateStore();
        var now = BaseTime;
        var deadLetteredId = Guid.NewGuid();
        var pendingId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(deadLetteredId, now)).ConfigureAwait(false);
        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "large-list-publisher",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        await store.StateWriter.PersistAsync([leased[0].AsDeadLettered(Failure("manual replay"))]).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(pendingId, now.AddSeconds(1))).ConfigureAwait(false);

        Guid[] messageIds = [deadLetteredId, pendingId, .. Enumerable.Range(0, 2_500).Select(_ => Guid.NewGuid())];

        var requeued = await store.DeadLetterStore.RequeueAsync(messageIds).ConfigureAwait(false);

        requeued.Requested.Should().Be(messageIds.Length);
        requeued.Requeued.Should().Be(1);

        var page = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageIds = messageIds },
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        page.Items.Select(envelope => envelope.Id).Should().BeEquivalentTo([deadLetteredId, pendingId]);

        var deleted = await store.PurgeStore.PurgeAsync(new OutboxMessageFilter { MessageIds = messageIds }).ConfigureAwait(false);

        deleted.Should().Be(2);
    }

    /// <summary>
    ///     Verifies that a payload larger than 64 KB with characters outside any single-byte code page round-trips.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    /// <remarks>
    ///     MySQL <c>text</c> holds at most 64 KB, and SQL Server <c>text</c> keeps only characters in the database code
    ///     page, so a store mapping the payload to either loses data here.
    /// </remarks>
    [SkippableFact]
    public async Task EnqueueAsync_WithLargeUnicodePayload_ShouldRoundTripThePayload()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var payload = "{\"note\":\"" + string.Concat(Enumerable.Repeat("Grüße, 漢字, 😀 ", 6_000)) + "\"}";

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, BaseTime) with { Payload = payload }).ConfigureAwait(false);

        var page = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageId = messageId },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        page.Items.Should().ContainSingle();
        page.Items[0].Payload.Should().Be(payload);
    }

    /// <summary>
    ///     Verifies every outbox message predicate composes consistently for query and purge operations.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task CompleteFilter_ShouldMatchOnlyTheIntendedMessage()
    {
        var store = CreateStore();
        var now = BaseTime;
        var target = CreatePendingEnvelope(Guid.NewGuid(), now) with
        {
            ContractName = "tests.events.filtered",
            Topic = "orders.filtered",
            CorrelationId = "correlation-filtered",
            CausationId = "causation-filtered",
            TenantId = "tenant-filtered"
        };
        var other = CreatePendingEnvelope(Guid.NewGuid(), now.AddMinutes(5)) with
        {
            ContractName = "tests.events.other",
            Topic = "orders.other",
            CorrelationId = "correlation-other",
            CausationId = "causation-other",
            TenantId = "tenant-other"
        };
        await store.Writer.AddBatchAsync([target, other]).ConfigureAwait(false);

        var filter = new OutboxMessageFilter
        {
            MessageId = target.Id,
            MessageIds = [target.Id, other.Id],
            Statuses = [OutboxStatus.Pending],
            ContractName = target.ContractName,
            Topic = target.Topic,
            CorrelationId = target.CorrelationId,
            CausationId = target.CausationId,
            TenantId = target.TenantId,
            CreatedAfter = now.AddMinutes(-1),
            CreatedBefore = now.AddMinutes(1)
        };

        var page = await store.MessageQuery.QueryAsync(
            filter,
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);
        var deleted = await store.PurgeStore.PurgeAsync(filter).ConfigureAwait(false);

        page.Items.Should().ContainSingle().Which.Id.Should().Be(target.Id);
        deleted.Should().Be(1);
    }

    /// <summary>
    ///     Verifies batch append resolves a duplicate idempotency key to the original row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AddBatchAsync_ShouldReturnExistingRowForDuplicateIdempotencyKey()
    {
        var store = CreateStore();
        var now = BaseTime;
        var original = CreatePendingEnvelope(Guid.NewGuid(), now) with
        {
            TenantId = "tenant-batch",
            IdempotencyKey = "batch-key"
        };
        var first = await store.Writer.EnqueueAsync(original).ConfigureAwait(false);

        var batch = await store.Writer.AddBatchAsync([
            original with { Id = Guid.NewGuid(), Payload = "{\"changed\":true}" },
            CreatePendingEnvelope(Guid.NewGuid(), now.AddSeconds(1)) with
            {
                TenantId = "tenant-batch",
                IdempotencyKey = "batch-key-2"
            }
        ]).ConfigureAwait(false);

        batch.Should().HaveCount(2);
        batch[0].Outcome.Should().Be(OutboxEnqueueOutcome.AlreadyEnqueued);
        batch[0].Envelope.Id.Should().Be(first.Envelope.Id);
        batch[0].Envelope.Payload.Should().Be(first.Envelope.Payload);
        batch[1].Outcome.Should().Be(OutboxEnqueueOutcome.Enqueued);
    }

    /// <summary>
    ///     Verifies strict batch replay rejects changed content for an existing message identifier.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AddBatchAsync_WithStrictChangedReplay_ShouldThrow()
    {
        var store = CreateStore();
        var original = CreatePendingEnvelope(Guid.NewGuid(), BaseTime);
        await store.Writer.EnqueueAsync(original).ConfigureAwait(false);

        var action = () => store.Writer.AddBatchAsync([
            original with
            {
                Payload = "{\"changed\":true}",
                IdempotencyConflictMode = IdempotencyConflictMode.Strict
            }
        ]);

        await action.Should().ThrowAsync<IdempotencyConflictException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Enqueues one envelope and moves it to a failing state through a lease.
    /// </summary>
    /// <param name="store">The store contracts under test.</param>
    /// <param name="envelope">The pending envelope to enqueue.</param>
    /// <param name="leaseNow">The lease timestamp honored by stores without a database clock.</param>
    /// <param name="error">The error text recorded for the failure.</param>
    /// <param name="deadLetter">Whether the message is dead-lettered instead of left failed.</param>
    /// <returns>A task that represents the asynchronous seeding.</returns>
    private static async Task FailOneAsync(
        OutboxStoreContracts store,
        OutboxEnvelope envelope,
        DateTimeOffset leaseNow,
        string error,
        bool deadLetter)
    {
        await store.Writer.EnqueueAsync(envelope).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = leaseNow,
            LeaseDuration = TimeSpan.FromMinutes(1),
            TenantId = envelope.TenantId
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();
        leased[0].Id.Should().Be(envelope.Id);

        var terminal = deadLetter
            ? leased[0].AsDeadLettered(Failure(error))
            : leased[0].AsFailed(Failure(error));

        await store.StateWriter.PersistAsync([terminal]).ConfigureAwait(false);
    }

    /// <summary>
    ///     Waits past a database clock tick so sequential leases record distinct attempt timestamps.
    /// </summary>
    /// <remarks>
    ///     Stores without a database clock honor the caller timestamp, so no wait is needed. Stores with one stamp the
    ///     database time, and coarse clocks need a real second boundary between two leases under test.
    /// </remarks>
    /// <returns>A task that represents the asynchronous wait.</returns>
    private async Task SeparateLeaseTimestampsAsync()
    {
        if (UsesDatabaseClock)
        {
            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Creates a pending envelope for contract tests.
    /// </summary>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="createdAt">The creation timestamp.</param>
    /// <returns>A pending envelope.</returns>
    protected static OutboxEnvelope CreatePendingEnvelope(Guid messageId, DateTimeOffset createdAt)
    {
        return new OutboxEnvelope
        {
            Id = messageId,
            ContractName = "tests.events.submitted",
            ContractVersion = 1,
            Payload = "{\"orderId\":\"1\"}",
            CreatedAt = createdAt,
            Status = OutboxStatus.Pending,
            AttemptCount = 0
        };
    }

    /// <summary>
    ///     Waits until a database clock has passed a visibility timestamp with a scheduling margin.
    /// </summary>
    /// <param name="visibleAfter">The timestamp that must be in the past before the method returns.</param>
    /// <returns>A task that represents the asynchronous wait.</returns>
    private static async Task WaitUntilVisibleAsync(DateTimeOffset visibleAfter)
    {
        var delay = visibleAfter - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(250);
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that a relational store uses its database clock instead of a skewed caller timestamp.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    protected async Task AssertDatabaseClockIgnoresCallerSkewAsync()
    {
        var store = CreateStore();
        var futureId = Guid.NewGuid();
        var readyId = Guid.NewGuid();
        var visibleAfter = DateTimeOffset.UtcNow.AddHours(1);
        var skewedNow = DateTimeOffset.UtcNow.AddYears(10);

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(futureId, BaseTime) with
        {
            VisibleAfter = visibleAfter
        }).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(readyId, BaseTime.AddSeconds(1))).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "skewed-publisher",
            Now = skewedNow,
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();
        leased[0].Id.Should().Be(readyId);
        leased[0].LeaseExpiresAt.Should().NotBeNull();
        leased[0].LeaseExpiresAt.Should().BeBefore(skewedNow.AddYears(-1));
    }

    /// <summary>
    ///     Verifies that an explicit <see cref="ManualTimeProvider" /> governs delayed row visibility: a skewed
    ///     caller timestamp cannot lease a row whose visible-after is still ahead on the explicit clock, and
    ///     advancing the clock past visible-after unlocks the row with lease stamps from the advanced instant.
    /// </summary>
    /// <param name="store">The store contracts under test, built with <paramref name="clock" /> as its time provider.</param>
    /// <param name="clock">The explicit clock the store reads lease visibility and lease stamps from.</param>
    /// <returns>A task that represents the asynchronous test.</returns>
    protected static async Task AssertExplicitClockUnlocksDelayedRowAsync(OutboxStoreContracts store, ManualTimeProvider clock)
    {
        var delayedId = Guid.NewGuid();
        var readyId = Guid.NewGuid();
        var now = clock.GetUtcNow();
        var leaseDuration = TimeSpan.FromMinutes(5);

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(delayedId, now) with
        {
            VisibleAfter = now.AddMinutes(10)
        }).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(readyId, now.AddSeconds(1))).ConfigureAwait(false);

        var skewed = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now.AddYears(10),
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);

        skewed.Should().ContainSingle();
        skewed[0].Id.Should().Be(readyId);
        skewed[0].LastAttemptedAt.Should().Be(now);
        skewed[0].LeaseExpiresAt.Should().Be(now.Add(leaseDuration));

        await store.StateWriter.PersistAsync([skewed[0].AsPublished(now)]).ConfigureAwait(false);

        var stillHidden = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now.AddYears(10),
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);

        stillHidden.Should().BeEmpty();

        clock.Advance(TimeSpan.FromMinutes(11));

        var unlocked = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);

        unlocked.Should().ContainSingle();
        unlocked[0].Id.Should().Be(delayedId);
        unlocked[0].LastAttemptedAt.Should().Be(now.AddMinutes(11));
        unlocked[0].LeaseExpiresAt.Should().Be(now.AddMinutes(11).Add(leaseDuration));
    }

    /// <summary>
    ///     Verifies that an explicit <see cref="ManualTimeProvider" /> governs retry visibility: a failed row stays
    ///     unleased while its visible-after is ahead on the explicit clock even when the caller timestamp is skewed
    ///     into the future, and advancing the clock past visible-after makes the row leasable again.
    /// </summary>
    /// <param name="store">The store contracts under test, built with <paramref name="clock" /> as its time provider.</param>
    /// <param name="clock">The explicit clock the store reads lease visibility and lease stamps from.</param>
    /// <returns>A task that represents the asynchronous test.</returns>
    protected static async Task AssertExplicitClockUnlocksRetryRowAsync(OutboxStoreContracts store, ManualTimeProvider clock)
    {
        var messageId = Guid.NewGuid();
        var now = clock.GetUtcNow();
        var leaseDuration = TimeSpan.FromMinutes(5);
        var visibleAfter = now.AddMinutes(10);

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();
        leased[0].AttemptCount.Should().Be(1);

        await store.StateWriter.PersistAsync([leased[0].AsFailed(Failure("publisher unavailable"), visibleAfter)]).ConfigureAwait(false);

        var skewed = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-2",
            Now = now.AddYears(10),
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);

        skewed.Should().BeEmpty();

        clock.Advance(TimeSpan.FromMinutes(11));

        var retried = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-2",
            Now = now,
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);

        retried.Should().ContainSingle();
        retried[0].Id.Should().Be(messageId);
        retried[0].Status.Should().Be(OutboxStatus.Publishing);
        retried[0].AttemptCount.Should().Be(2);
        retried[0].LastAttemptedAt.Should().Be(now.AddMinutes(11));
        retried[0].LeaseExpiresAt.Should().Be(now.AddMinutes(11).Add(leaseDuration));

        await store.StateWriter.PersistAsync([retried[0].AsPublished(clock.GetUtcNow())]).ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that an explicit <see cref="ManualTimeProvider" /> governs lease expiry without a real-time wait:
    ///     the lease stays with its owner while the explicit clock is inside the lease duration, and advancing the
    ///     clock past the stored expiry lets another publisher reclaim the row with the next lease generation.
    /// </summary>
    /// <param name="store">The store contracts under test, built with <paramref name="clock" /> as its time provider.</param>
    /// <param name="clock">The explicit clock the store reads lease expiry from.</param>
    /// <returns>A task that represents the asynchronous test.</returns>
    protected static async Task AssertExplicitClockReclaimsExpiredLeaseAsync(OutboxStoreContracts store, ManualTimeProvider clock)
    {
        var messageId = Guid.NewGuid();
        var now = clock.GetUtcNow();
        var leaseDuration = TimeSpan.FromMinutes(1);

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var staleLease = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-a",
            Now = now,
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);

        staleLease.Should().ContainSingle();
        staleLease[0].LeaseExpiresAt.Should().Be(now.Add(leaseDuration));

        var contested = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-b",
            Now = now,
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);

        contested.Should().BeEmpty();

        clock.Advance(TimeSpan.FromMinutes(2));

        var reclaimed = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-b",
            Now = now,
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);

        reclaimed.Should().ContainSingle();
        reclaimed[0].Id.Should().Be(messageId);
        reclaimed[0].LeaseOwner.Should().Be("publisher-b");
        reclaimed[0].AttemptCount.Should().Be(2);
        reclaimed[0].LeaseGeneration.Should().Be(staleLease[0].LeaseGeneration + 1);
        reclaimed[0].LeaseExpiresAt.Should().Be(now.AddMinutes(2).Add(leaseDuration));

        var stalePersist = await store.StateWriter.PersistAsync([staleLease[0].AsPublished(clock.GetUtcNow())]).ConfigureAwait(false);
        stalePersist.AppliedCount.Should().Be(0);

        var currentPersist = await store.StateWriter.PersistAsync([reclaimed[0].AsPublished(clock.GetUtcNow())]).ConfigureAwait(false);
        currentPersist.AppliedCount.Should().Be(1);
    }

    /// <summary>
    ///     Verifies that lease renewal on an explicit <see cref="ManualTimeProvider" /> computes the new expiry from
    ///     the explicit clock plus the renewal duration, ignoring the caller-supplied requested expiry.
    /// </summary>
    /// <param name="store">The store contracts under test, built with <paramref name="clock" /> as its time provider.</param>
    /// <param name="clock">The explicit clock the store reads renewal expiry from.</param>
    /// <returns>A task that represents the asynchronous test.</returns>
    protected static async Task AssertExplicitClockRenewalAsync(OutboxStoreContracts store, ManualTimeProvider clock)
    {
        var messageId = Guid.NewGuid();
        var now = clock.GetUtcNow();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = now,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();

        clock.Advance(TimeSpan.FromMinutes(4));

        var renewed = await store.Lease.RenewLeaseAsync(
            new LeaseRenewalRequest(
                messageId,
                "publisher-1",
                leased[0].LeaseGeneration,
                TimeSpan.FromMinutes(10),
                now.AddYears(10))).ConfigureAwait(false);

        renewed.Should().BeTrue();

        var page = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageId = messageId },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        page.Items.Should().ContainSingle();
        page.Items[0].LeaseExpiresAt.Should().Be(now.AddMinutes(4).AddMinutes(10));
    }

    /// <summary>
    ///     Verifies that message queries filter by status and support keyset pagination.
    /// </summary>
    /// <returns>A task that completes when the check finishes.</returns>
    [SkippableFact]
    public async Task QueryAsync_ShouldFilterAndPageByCreatedAt()
    {
        var store = CreateStore();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var thirdId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(firstId, now) with { ContractName = "tests.events.a", Topic = "topic.a" }).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(secondId, now.AddSeconds(1)) with { ContractName = "tests.events.b", Topic = "topic.b" }).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = now.AddSeconds(2),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        await store.StateWriter.PersistAsync([leased[0].AsPublished(DateTimeOffset.UtcNow)]).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(thirdId, now.AddSeconds(3)) with { ContractName = "tests.events.a", Topic = "topic.a" }).ConfigureAwait(false);

        var pendingPage = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { Statuses = [OutboxStatus.Pending] },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        pendingPage.Items.Should().ContainSingle();
        pendingPage.Items[0].Id.Should().Be(secondId);
        pendingPage.HasMore.Should().BeTrue();

        var topicPage = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { Topic = "topic.a" },
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        topicPage.Items.Should().HaveCount(2);
        topicPage.Items.Select(envelope => envelope.Id).Should().BeEquivalentTo([firstId, thirdId]);
    }

    /// <summary>
    ///     Verifies that purge deletes only rows that match the supplied filter.
    /// </summary>
    /// <returns>A task that completes when the check finishes.</returns>
    [SkippableFact]
    public async Task PurgeAsync_ShouldDeleteMatchingRows()
    {
        var store = CreateStore();
        var pendingId = Guid.NewGuid();
        var publishedId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(pendingId, now)).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(publishedId, now.AddSeconds(1))).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "publisher-1",
            Now = now.AddSeconds(2),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        await store.StateWriter.PersistAsync([leased[0].AsPublished(DateTimeOffset.UtcNow)]).ConfigureAwait(false);

        var deleted = await store.PurgeStore.PurgeAsync(new OutboxMessageFilter
        {
            Statuses = [OutboxStatus.Published]
        }).ConfigureAwait(false);

        deleted.Should().Be(1);

        var remaining = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter(),
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        remaining.Items.Should().ContainSingle();
        remaining.Items[0].Id.Should().Be(publishedId);
    }

    /// <summary>
    ///     Verifies strict identical replay of an unscoped envelope returns the existing outcome.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AddAsync_WithStrictIdenticalUnscopedReplay_ShouldReturnExistingOutcome()
    {
        var store = CreateStore();
        var original = CreatePendingEnvelope(Guid.NewGuid(), BaseTime) with
        {
            TenantId = null,
            IdempotencyConflictMode = IdempotencyConflictMode.Strict
        };

        var first = await store.Writer.EnqueueAsync(original).ConfigureAwait(false);
        var replay = await store.Writer.EnqueueAsync(original).ConfigureAwait(false);

        first.Outcome.Should().Be(OutboxEnqueueOutcome.Enqueued);
        replay.Outcome.Should().Be(OutboxEnqueueOutcome.AlreadyEnqueued);
        replay.Envelope.Id.Should().Be(first.Envelope.Id);
        replay.Envelope.Payload.Should().Be(first.Envelope.Payload);
    }

    /// <summary>
    ///     Verifies strict identical same-identifier batch replay of unscoped envelopes returns existing outcomes.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AddBatchAsync_WithStrictIdenticalUnscopedSameId_ShouldReturnExistingOutcome()
    {
        var store = CreateStore();
        var messageId = Guid.NewGuid();
        var first = CreatePendingEnvelope(messageId, BaseTime) with
        {
            TenantId = null,
            IdempotencyConflictMode = IdempotencyConflictMode.Strict
        };

        var results = await store.Writer.AddBatchAsync([first, first]).ConfigureAwait(false);

        results.Should().HaveCount(2);
        results[0].Outcome.Should().Be(OutboxEnqueueOutcome.Enqueued);
        results[1].Outcome.Should().Be(OutboxEnqueueOutcome.AlreadyEnqueued);
        results[1].Envelope.Id.Should().Be(messageId);
    }

    /// <summary>
    ///     Verifies an empty-string tenant query matches only unscoped rows.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task QueryAsync_WithEmptyTenantFilter_ShouldMatchOnlyUnscopedRows()
    {
        var store = CreateStore();
        var now = BaseTime;
        var unscopedId = Guid.NewGuid();
        var scopedId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(unscopedId, now) with { TenantId = null }).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(scopedId, now.AddSeconds(1)) with { TenantId = "tenant-a" }).ConfigureAwait(false);

        var page = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { TenantId = string.Empty },
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        page.Items.Should().ContainSingle();
        page.Items[0].Id.Should().Be(unscopedId);
    }

    /// <summary>
    ///     Verifies an empty-string tenant purge deletes only unscoped rows.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task PurgeAsync_WithEmptyTenantFilter_ShouldDeleteOnlyUnscopedRows()
    {
        var store = CreateStore();
        var now = BaseTime;
        var unscopedId = Guid.NewGuid();
        var scopedId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(unscopedId, now) with { TenantId = null }).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(scopedId, now.AddSeconds(1)) with { TenantId = "tenant-a" }).ConfigureAwait(false);

        var deleted = await store.PurgeStore.PurgeAsync(new OutboxMessageFilter { TenantId = string.Empty }).ConfigureAwait(false);

        deleted.Should().Be(1);

        var remaining = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter(),
            new OutboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        remaining.Items.Should().ContainSingle();
        remaining.Items[0].Id.Should().Be(scopedId);
    }

    /// <summary>
    ///     Verifies an empty-string tenant lease claims only unscoped rows.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeasePendingAsync_WithEmptyTenantFilter_ShouldLeaseOnlyUnscopedRows()
    {
        var store = CreateStore();
        var now = BaseTime;
        var unscopedId = Guid.NewGuid();
        var scopedId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(unscopedId, now) with { TenantId = null }).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(scopedId, now.AddSeconds(1)) with { TenantId = "tenant-a" }).ConfigureAwait(false);

        var leased = await store.Lease.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "publisher-1",
            Now = now.AddSeconds(2),
            LeaseDuration = TimeSpan.FromMinutes(1),
            TenantId = string.Empty
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();
        leased[0].Id.Should().Be(unscopedId);
    }

    /// <summary>
    ///     Verifies persisting a non-terminal envelope throws instead of overwriting the row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task PersistAsync_WithNonTerminalEnvelope_ShouldThrow()
    {
        var store = CreateStore();
        var pending = CreatePendingEnvelope(Guid.NewGuid(), BaseTime);

        var action = () => store.StateWriter.PersistAsync([pending]);

        await action.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Resolves the targeted lease role from the store under test.
    /// </summary>
    /// <param name="store">The store contracts under test.</param>
    /// <returns>The targeted lease store.</returns>
    private static IOutboxTargetedLeaseStore GetTargetedLeaseStore(OutboxStoreContracts store)
    {
        store.Lease.Should().BeAssignableTo<IOutboxTargetedLeaseStore>();
        return (IOutboxTargetedLeaseStore) store.Lease;
    }

    /// <summary>
    ///     Verifies that a targeted lease claims only the listed pending messages and leaves unlisted messages pending.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeaseByIdAsync_WhenRequestListsPendingRows_ShouldLeaseOnlyListedRows()
    {
        var store = CreateStore();
        var targeted = GetTargetedLeaseStore(store);
        var now = BaseTime;
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var unlistedId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(firstId, now)).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(secondId, now.AddSeconds(1))).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(unlistedId, now.AddSeconds(2))).ConfigureAwait(false);

        var leased = await targeted.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [firstId, secondId],
            LeaseOwner = "publisher-1",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leased.Select(envelope => envelope.Id).Should().BeEquivalentTo([firstId, secondId]);
        leased.Should().OnlyContain(envelope => envelope.Status == OutboxStatus.Publishing);
        leased.Should().OnlyContain(envelope => envelope.LeaseOwner == "publisher-1");
        leased.Should().OnlyContain(envelope => envelope.LeaseExpiresAt != null);
        leased.Should().OnlyContain(envelope => envelope.AttemptCount == 1);

        var remaining = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageId = unlistedId },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        remaining.Items.Should().ContainSingle();
        remaining.Items[0].Status.Should().Be(OutboxStatus.Pending);
    }

    /// <summary>
    ///     Verifies that a targeted release returns a leased message to pending, visible from the requested time, with
    ///     the attempt uncounted, and that a release with a stale lease generation changes nothing.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task ReleaseByIdAsync_WhenLeaseMatches_ShouldReturnMessageToPendingVisibleFromRequestedTime()
    {
        var store = CreateStore();
        var targeted = GetTargetedLeaseStore(store);
        var now = BaseTime;
        var messageId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var leased = await targeted.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "publisher-1",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        var envelope = leased.Should().ContainSingle().Which;
        var visibleAfter = now.AddMinutes(2);

        var stale = await targeted.ReleaseByIdAsync(
            new OutboxTargetedReleaseRequest(messageId, "publisher-1", envelope.LeaseGeneration + 1, visibleAfter)).ConfigureAwait(false);
        stale.Should().BeFalse();

        var released = await targeted.ReleaseByIdAsync(
            new OutboxTargetedReleaseRequest(messageId, "publisher-1", envelope.LeaseGeneration, visibleAfter)).ConfigureAwait(false);
        released.Should().BeTrue();

        var stored = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageId = messageId },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        var row = stored.Items.Should().ContainSingle().Which;
        row.Status.Should().Be(OutboxStatus.Pending);
        row.LeaseOwner.Should().BeNull();
        row.AttemptCount.Should().Be(0);
        row.VisibleAfter.Should().NotBeNull();
        row.VisibleAfter!.Value.Should().BeCloseTo(visibleAfter, TimeSpan.FromSeconds(1));
    }

    /// <summary>
    ///     Verifies that a targeted lease skips actively leased, published, dead-lettered, and unknown messages.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeaseByIdAsync_WhenRowsAreLeasedPublishedOrDeadLettered_ShouldSkipUnclaimableRows()
    {
        var store = CreateStore();
        var targeted = GetTargetedLeaseStore(store);
        var now = BaseTime;
        var pendingId = Guid.NewGuid();
        var leasedId = Guid.NewGuid();
        var publishedId = Guid.NewGuid();
        var deadLetteredId = Guid.NewGuid();
        var unknownId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(pendingId, now)).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(leasedId, now.AddSeconds(1))).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(publishedId, now.AddSeconds(2))).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(deadLetteredId, now.AddSeconds(3))).ConfigureAwait(false);

        var setup = await targeted.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [leasedId, publishedId, deadLetteredId],
            LeaseOwner = "publisher-setup",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        setup.Should().HaveCount(3);

        var toPublish = setup.Single(envelope => envelope.Id == publishedId);
        var toDeadLetter = setup.Single(envelope => envelope.Id == deadLetteredId);

        await store.StateWriter.PersistAsync([
            toPublish.AsPublished(DateTimeOffset.UtcNow),
            toDeadLetter.AsDeadLettered(Failure("poison message"))
        ]).ConfigureAwait(false);

        var leased = await targeted.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [pendingId, leasedId, publishedId, deadLetteredId, unknownId],
            LeaseOwner = "publisher-targeted",
            Now = now.AddMinutes(2),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle().Which.Id.Should().Be(pendingId);

        var stillLeased = await store.MessageQuery.QueryAsync(
            new OutboxMessageFilter { MessageId = leasedId },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        stillLeased.Items.Should().ContainSingle();
        stillLeased.Items[0].Status.Should().Be(OutboxStatus.Publishing);
        stillLeased.Items[0].LeaseOwner.Should().Be("publisher-setup");
    }

    /// <summary>
    ///     Verifies that a targeted lease claims a pending message even when its visibility timestamp is in the
    ///     future.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeaseByIdAsync_WhenVisibleAfterIsInFuture_ShouldLeaseRow()
    {
        var store = CreateStore();
        var targeted = GetTargetedLeaseStore(store);
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now) with
        {
            VisibleAfter = now.AddHours(2)
        }).ConfigureAwait(false);

        var leased = await targeted.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "publisher-1",
            Now = now.AddMinutes(30),
            LeaseDuration = TimeSpan.FromMinutes(1)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle().Which.Id.Should().Be(messageId);
        leased[0].Status.Should().Be(OutboxStatus.Publishing);
    }

    /// <summary>
    ///     Verifies that a targeted lease records the owner, expiry, attempt count, and lease generation.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeaseByIdAsync_ShouldIncrementAttemptCountAndLeaseGeneration()
    {
        var store = CreateStore();
        var targeted = GetTargetedLeaseStore(store);
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var first = await targeted.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "publisher-1",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        first.Should().ContainSingle();
        first[0].AttemptCount.Should().Be(1);
        first[0].LeaseOwner.Should().Be("publisher-1");
        first[0].LeaseExpiresAt.Should().NotBeNull();
        first[0].LastAttemptedAt.Should().NotBeNull();

        await store.StateWriter.PersistAsync([first[0].AsFailed(Failure("temporary"), now.AddHours(1))]).ConfigureAwait(false);

        var second = await targeted.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "publisher-2",
            Now = now.AddMinutes(2),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        second.Should().ContainSingle();
        second[0].AttemptCount.Should().Be(2);
        second[0].LeaseGeneration.Should().Be(first[0].LeaseGeneration + 1);
        second[0].LeaseOwner.Should().Be("publisher-2");
        second[0].Status.Should().Be(OutboxStatus.Publishing);
    }

    /// <summary>
    ///     Verifies that two concurrent targeted leases claim disjoint message sets.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeaseByIdAsync_ConcurrentCallers_ShouldLeaseDisjointMessages()
    {
        var store = CreateStore();
        var targeted = GetTargetedLeaseStore(store);
        var now = BaseTime;
        var messageId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now)).ConfigureAwait(false);

        var request = new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "publisher",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        };

        var firstBatchTask = targeted.LeaseByIdAsync(request with { LeaseOwner = "publisher-a" });
        var secondBatchTask = targeted.LeaseByIdAsync(request with { LeaseOwner = "publisher-b" });
        await Task.WhenAll(firstBatchTask, secondBatchTask).ConfigureAwait(false);
        var firstBatch = await firstBatchTask.ConfigureAwait(false);
        var secondBatch = await secondBatchTask.ConfigureAwait(false);

        var leasedIds = firstBatch.Select(envelope => envelope.Id)
            .Concat(secondBatch.Select(envelope => envelope.Id))
            .ToArray();

        leasedIds.Should().HaveCount(1);
        leasedIds.Should().OnlyHaveUniqueItems();
        leasedIds[0].Should().Be(messageId);
    }

    /// <summary>
    ///     Verifies that a targeted lease with more identifiers than SQL Server allows as command parameters still
    ///     claims the stored rows.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    /// <remarks>
    ///     EF Core 10 sends a list as one parameter per element by default, and SQL Server rejects more than 2,100.
    /// </remarks>
    [SkippableFact]
    public async Task LeaseByIdAsync_WithMoreIdentifiersThanSqlServerParameterLimit_ShouldLeaseMatchingRows()
    {
        var store = CreateStore();
        var targeted = GetTargetedLeaseStore(store);
        var now = BaseTime;
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(firstId, now)).ConfigureAwait(false);
        await store.Writer.EnqueueAsync(CreatePendingEnvelope(secondId, now.AddSeconds(1))).ConfigureAwait(false);

        Guid[] messageIds = [firstId, secondId, .. Enumerable.Range(0, 2_500).Select(_ => Guid.NewGuid())];

        var leased = await targeted.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = messageIds,
            LeaseOwner = "publisher-1",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leased.Select(envelope => envelope.Id).Should().BeEquivalentTo([firstId, secondId]);
    }

    /// <summary>
    ///     Verifies that a targeted lease with a tenant filter does not claim a row stored for another tenant.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeaseByIdAsync_WhenTenantFilterDoesNotMatchStoredTenant_ShouldNotLeaseRow()
    {
        var store = CreateStore();
        var targeted = GetTargetedLeaseStore(store);
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now) with
        {
            TenantId = "tenant-b",
            IdempotencyKey = "tenant-b-targeted"
        }).ConfigureAwait(false);

        var leased = await targeted.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "publisher-a",
            Now = now.AddSeconds(1),
            LeaseDuration = TimeSpan.FromMinutes(1),
            TenantId = "tenant-a"
        }).ConfigureAwait(false);

        leased.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies that a targeted lease with a tenant filter claims a row stored for that tenant.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task LeaseByIdAsync_WhenTenantFilterMatchesStoredTenant_ShouldLeaseRow()
    {
        var store = CreateStore();
        var targeted = GetTargetedLeaseStore(store);
        var messageId = Guid.NewGuid();
        var now = BaseTime;

        await store.Writer.EnqueueAsync(CreatePendingEnvelope(messageId, now) with
        {
            TenantId = "tenant-a",
            IdempotencyKey = "tenant-a-targeted"
        }).ConfigureAwait(false);

        var leased = await targeted.LeaseByIdAsync(new OutboxTargetedLeaseRequest
        {
            MessageIds = [messageId],
            LeaseOwner = "publisher-a",
            Now = now.AddSeconds(1),
            LeaseDuration = TimeSpan.FromMinutes(1),
            TenantId = "tenant-a"
        }).ConfigureAwait(false);

        leased.Should().ContainSingle().Which.Id.Should().Be(messageId);
    }

    /// <summary>
    ///     Holds the outbox store roles exercised by contract tests.
    /// </summary>
    /// <param name="Writer">The writer role.</param>
    /// <param name="Lease">The lease role.</param>
    /// <param name="StateWriter">The state writer role.</param>
    /// <param name="DeadLetterStore">The dead-letter replay role.</param>
    /// <param name="Retention">The retention role.</param>
    /// <param name="Diagnostics">The diagnostics role.</param>
    /// <param name="MessageQuery">The message query role used by browse APIs.</param>
    /// <param name="PurgeStore">The purge role used by operator cleanup.</param>
    public sealed record OutboxStoreContracts(
        IOutboxStore Writer,
        IOutboxLeaseStore Lease,
        IOutboxStateWriter StateWriter,
        IOutboxDeadLetterStore DeadLetterStore,
        IOutboxRetentionStore Retention,
        IOutboxDiagnosticsStore Diagnostics,
        IOutboxMessageQuery MessageQuery,
        IOutboxPurgeStore PurgeStore);
}
