using System.Diagnostics;
using LiteBus.Events;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.Sqlite;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Outbox;

/// <summary>
///     Proves WAL-backed SQLite outbox leasing is disjoint across worker connections and that direct writes and
///     ambient unit-of-work writes reach a processor through the SQLite work signal.
/// </summary>
public sealed class SqliteOutboxWalConcurrencyTests : IClassFixture<SqliteOutboxTestFixture>
{
    /// <summary>
    ///     The number of independent worker connections used by the concurrency test.
    /// </summary>
    private const int WorkerCount = 6;

    /// <summary>
    ///     The number of rows seeded for the concurrency test.
    /// </summary>
    private const int MessageCount = 18;

    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly SqliteOutboxTestFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxWalConcurrencyTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public SqliteOutboxWalConcurrencyTests(SqliteOutboxTestFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    ///     Verifies that the store connection actually runs in WAL journal mode.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task OpenConnectionAsync_WhenFactoryUsesWal_ShouldReportWalJournalMode()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
        await using var configuredLease = lease.ConfigureAwait(false);
        using var command = lease.Connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";

        var journalMode = await command.ExecuteScalarAsync().ConfigureAwait(false);
        journalMode.Should().Be("wal");
    }

    /// <summary>
    ///     Verifies concurrent worker connections lease disjoint message identifiers from one WAL database.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task LeasePendingAsync_WithConcurrentWorkers_ShouldLeaseDisjointMessages()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var messageIds = Enumerable.Range(0, MessageCount).Select(_ => Guid.NewGuid()).ToArray();
        var options = new SqliteOutboxStoreOptions();

        var seedFactory = _fixture.CreateConnectionFactory();
        await using (seedFactory.ConfigureAwait(false))
        {
            var seedStore = new SqliteOutboxStore(seedFactory, options);
            var envelopes = messageIds
                .Select((id, index) => CreateEnvelope(id, now.AddMilliseconds(index)))
                .ToArray();

            (await seedStore.AddBatchAsync(envelopes).ConfigureAwait(false)).Should().HaveCount(MessageCount);
        }

        var factories = Enumerable.Range(0, WorkerCount)
            .Select(_ => _fixture.CreateConnectionFactory())
            .ToArray();

        try
        {
            var leaseTasks = factories.Select((factory, index) =>
            {
                var worker = new SqliteOutboxStore(factory, options);
                var request = new OutboxLeaseRequest
                {
                    BatchSize = MessageCount / WorkerCount,
                    LeaseOwner = $"worker-{index}",
                    Now = now,
                    LeaseDuration = TimeSpan.FromMinutes(5)
                };

                return worker.LeasePendingAsync(request);
            }).ToArray();

            var batches = await Task.WhenAll(leaseTasks).ConfigureAwait(false);
            var leasedIds = batches.SelectMany(batch => batch.Select(envelope => envelope.Id)).ToArray();

            leasedIds.Should().HaveCount(MessageCount);
            leasedIds.Should().OnlyHaveUniqueItems();
            leasedIds.Should().BeEquivalentTo(messageIds);

            for (var index = 0; index < batches.Length; index++)
            {
                batches[index].Should().HaveCount(MessageCount / WorkerCount);
                batches[index].Should().OnlyContain(envelope => envelope.LeaseOwner == $"worker-{index}");
            }
        }
        finally
        {
            await DisposeFactoriesAsync(factories).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies a per-tenant cap survives repeated leases over the same WAL database.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task LeasePendingAsync_WithMaxPerTenant_ShouldCapEveryLeaseByTenant()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var busyIds = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();
        var quietIds = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();

        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteOutboxStore(factory);

        var envelopes = busyIds
            .Select((id, index) => CreateEnvelope(id, now.AddMilliseconds(index)) with { TenantId = "tenant-busy" })
            .Concat(quietIds.Select((id, index) =>
                CreateEnvelope(id, now.AddMilliseconds(3 + index)) with { TenantId = "tenant-quiet" }))
            .ToArray();
        await store.AddBatchAsync(envelopes).ConfigureAwait(false);

        var first = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "capped-publisher-1",
            Now = now.AddMinutes(1),
            LeaseDuration = TimeSpan.FromMinutes(5),
            MaxPerTenant = 2
        }).ConfigureAwait(false);

        first.Should().HaveCount(4);
        first.Count(envelope => envelope.TenantId == "tenant-busy").Should().Be(2);
        first.Count(envelope => envelope.TenantId == "tenant-quiet").Should().Be(2);

        var second = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "capped-publisher-2",
            Now = now.AddMinutes(2),
            LeaseDuration = TimeSpan.FromMinutes(5),
            MaxPerTenant = 2
        }).ConfigureAwait(false);

        second.Should().HaveCount(2);
        second.Count(envelope => envelope.TenantId == "tenant-busy").Should().Be(1);
        second.Count(envelope => envelope.TenantId == "tenant-quiet").Should().Be(1);

        first.Select(envelope => envelope.Id).Concat(second.Select(envelope => envelope.Id))
            .Should().OnlyHaveUniqueItems();
    }

    /// <summary>
    ///     Verifies a direct store append wakes a waiting processor before the polling interval elapses.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task AddAsync_WithWorkSignal_ShouldWakeWaitingProcessorBeforePollTimeout()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        using var workSignal = new SqliteOutboxWorkSignal();
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteOutboxStore(factory, new SqliteOutboxStoreOptions(), workSignal);

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var stopwatch = Stopwatch.StartNew();
        var waiting = workSignal.WaitForWorkOrDelayAsync(TimeSpan.FromMinutes(1), cancellation.Token);

        await Task.Delay(TimeSpan.FromMilliseconds(150), cancellation.Token).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(Guid.NewGuid(), DateTimeOffset.UtcNow), cancellation.Token)
            .ConfigureAwait(false);
        await waiting.ConfigureAwait(false);
        stopwatch.Stop();

        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        (await store.GetStatusCountsAsync(cancellation.Token).ConfigureAwait(false)).Values.Sum().Should().Be(1);
    }

    /// <summary>
    ///     Verifies a staged outbox message is committed and signals the work listener when the unit of work commits.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task UseExistingConnection_WhenUnitOfWorkCommits_ShouldPersistAndSignalMessage()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        using var workSignal = new SqliteOutboxWorkSignal();
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteOutboxStore(factory, new SqliteOutboxStoreOptions(), workSignal);
        var unitOfWork = new SqliteUnitOfWork(factory);
        await using var configuredUnitOfWork = unitOfWork.ConfigureAwait(false);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        await unitOfWork.BeginAsync(cancellation.Token).ConfigureAwait(false);
        unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
        var boundStore = store.UseExistingConnection(connection!, transaction!);

        var waiting = workSignal.WaitForWorkOrDelayAsync(TimeSpan.FromMinutes(1), cancellation.Token);
        await boundStore.AddAsync(CreateEnvelope(Guid.NewGuid(), DateTimeOffset.UtcNow), cancellation.Token)
            .ConfigureAwait(false);

        (await store.GetStatusCountsAsync(cancellation.Token).ConfigureAwait(false)).Values.Sum().Should().Be(0);

        await unitOfWork.CommitAsync(cancellation.Token).ConfigureAwait(false);
        await workSignal.OnCommittedAsync(cancellation.Token).ConfigureAwait(false);
        await waiting.ConfigureAwait(false);

        (await store.GetStatusCountsAsync(cancellation.Token).ConfigureAwait(false)).Values.Sum().Should().Be(1);
    }

    /// <summary>
    ///     Verifies a staged outbox message disappears when the ambient unit of work rolls back.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task UseExistingConnection_WhenUnitOfWorkRollsBack_ShouldDiscardMessage()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteOutboxStore(factory);
        var unitOfWork = new SqliteUnitOfWork(factory);
        await using var configuredUnitOfWork = unitOfWork.ConfigureAwait(false);

        await unitOfWork.BeginAsync().ConfigureAwait(false);
        unitOfWork.TryGetCurrent(out var connection, out var transaction).Should().BeTrue();
        var boundStore = store.UseExistingConnection(connection!, transaction!);

        await boundStore.AddAsync(CreateEnvelope(Guid.NewGuid(), DateTimeOffset.UtcNow)).ConfigureAwait(false);
        await unitOfWork.RollbackAsync().ConfigureAwait(false);

        (await store.GetStatusCountsAsync().ConfigureAwait(false)).Values.Sum().Should().Be(0);
    }

    /// <summary>
    ///     Verifies a composed LiteBus host enqueues and publishes an event through the SQLite outbox store.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task ProcessPendingAsync_OverSqliteStorage_ShouldPublishEventEndToEnd()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var recorder = new SqliteOutboxEventRecorder();
        var services = new ServiceCollection();
        services.AddSingleton(recorder);

        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddEvents(builder =>
            {
                builder.Register<SqliteOutboxEventHandler>();
            });

            registry.AddOutbox(builder =>
            {
                builder.UseSqliteStorage(sqlite =>
                {
                    sqlite.UseConnectionFactory(_fixture.CreateConnectionFactory());
                    sqlite.UseOptions(new SqliteOutboxStoreOptions());
                    sqlite.DisableSchemaInitialization();
                });

                builder.Contracts.Register<SqliteOutboxEvent>("tests.events.sqlite.submitted");

                builder.UseProcessorOptions(new OutboxProcessorOptions
                {
                    BatchSize = 10,
                    LeaseOwner = "sqlite-outbox-e2e",
                    Retry = new RetryOptions { UseJitter = false }
                });

                builder.UseInProcessDispatch();
            });
        });

        var provider = services.BuildServiceProvider();
        await using var configuredProvider = provider.ConfigureAwait(false);

        var outbox = provider.GetRequiredService<IOutbox>();
        var orderId = Guid.NewGuid();
        await outbox.EnqueueAsync(OutboxEnqueueItem<SqliteOutboxEvent>.WithIdentity(
            new SqliteOutboxEvent { OrderId = orderId },
            Guid.NewGuid())).ConfigureAwait(false);

        var processor = provider.GetRequiredService<IOutboxProcessor>();
        var pass = await processor.ProcessPendingAsync().ConfigureAwait(false);

        pass.LeasedCount.Should().Be(1);
        recorder.Events.Should().ContainSingle(@event => @event.OrderId == orderId);

        var diagnostics = provider.GetRequiredService<IOutboxDiagnosticsStore>();
        var counts = await diagnostics.GetStatusCountsAsync().ConfigureAwait(false);
        counts[OutboxStatus.Published].Should().Be(1);
    }

    /// <summary>
    ///     Creates a pending envelope for one outbox row.
    /// </summary>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="createdAt">The creation timestamp.</param>
    /// <returns>A pending envelope with a unique idempotency key.</returns>
    private static OutboxEnvelope CreateEnvelope(Guid messageId, DateTimeOffset createdAt)
    {
        return new OutboxEnvelope
        {
            Id = messageId,
            ContractName = "tests.events.sqlite.submitted",
            ContractVersion = 1,
            Payload = """{"orderId":"1"}""",
            CreatedAt = createdAt,
            Status = OutboxStatus.Pending,
            AttemptCount = 0,
            IdempotencyKey = $"sqlite-outbox:{messageId:N}"
        };
    }

    /// <summary>
    ///     Disposes the worker connection factories after a concurrency test.
    /// </summary>
    /// <param name="factories">The factories to dispose.</param>
    /// <returns>A task that completes once every factory is disposed.</returns>
    private static async Task DisposeFactoriesAsync(IEnumerable<SqliteConnectionFactory> factories)
    {
        foreach (var factory in factories)
        {
            await factory.DisposeAsync().ConfigureAwait(false);
        }
    }
}
