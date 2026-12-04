using System.Diagnostics;
using LiteBus.Commands;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.Sqlite;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Inbox;

/// <summary>
///     Proves WAL-backed SQLite inbox leasing is disjoint across worker connections, batch deduplication holds across
///     batches, and the inbox work signal observes ambient unit-of-work commits and rollbacks.
/// </summary>
public sealed class SqliteInboxWalConcurrencyTests : IClassFixture<SqliteInboxTestFixture>
{
    /// <summary>
    ///     The number of independent worker connections used by the concurrency test.
    /// </summary>
    private const int WorkerCount = 6;

    /// <summary>
    ///     The number of rows seeded for the concurrency test.
    /// </summary>
    private const int MessageCount = 12;

    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly SqliteInboxTestFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxWalConcurrencyTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public SqliteInboxWalConcurrencyTests(SqliteInboxTestFixture fixture)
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

        var seedFactory = _fixture.CreateConnectionFactory();
        await using (seedFactory.ConfigureAwait(false))
        {
            var seedStore = new SqliteInboxStore(seedFactory);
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
                var worker = new SqliteInboxStore(factory);
                var request = new InboxLeaseRequest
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
    ///     Verifies a duplicate idempotency key collapses rows from separate batches onto the original row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task AddBatchAsync_WithIdempotencyKeyRepeatedAcrossBatches_ShouldDeduplicate()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
        var now = DateTimeOffset.UtcNow;
        const string idempotencyKey = "sqlite-inbox-repeated-key";

        InboxEnvelope[] firstBatch = [
            CreateEnvelope(Guid.NewGuid(), now, idempotencyKey),
            CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(1), idempotencyKey),
            CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(2), idempotencyKey)
        ];
        var first = await store.AddBatchAsync(firstBatch).ConfigureAwait(false);

        first.Should().HaveCount(3);
        first[0].Outcome.Should().Be(InboxAcceptOutcome.Accepted);
        first[1].Outcome.Should().Be(InboxAcceptOutcome.AlreadyAccepted);
        first[2].Outcome.Should().Be(InboxAcceptOutcome.AlreadyAccepted);
        first[1].Envelope.Id.Should().Be(first[0].Envelope.Id);
        first[2].Envelope.Id.Should().Be(first[0].Envelope.Id);

        var second = await store.AddBatchAsync([
            CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(3), idempotencyKey),
            CreateEnvelope(Guid.NewGuid(), now.AddMilliseconds(4), idempotencyKey)
        ]).ConfigureAwait(false);

        second.Should().HaveCount(2);
        second.Should().OnlyContain(result => result.Outcome == InboxAcceptOutcome.AlreadyAccepted);
        second.Should().OnlyContain(result => result.Envelope.Id == first[0].Envelope.Id);
        (await store.GetStatusCountsAsync().ConfigureAwait(false)).Values.Sum().Should().Be(1);
    }

    /// <summary>
    ///     Verifies explicit signals and committed-unit-of-work notifications wake a waiting inbox processor.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task WaitForWorkOrDelayAsync_WhenWorkIsSignalled_ShouldWakeBeforePollTimeout()
    {
        using var workSignal = new SqliteInboxWorkSignal();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        var firstStopwatch = Stopwatch.StartNew();
        var firstWait = workSignal.WaitForWorkOrDelayAsync(TimeSpan.FromMinutes(1), cancellation.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(150), cancellation.Token).ConfigureAwait(false);
        workSignal.Signal();
        await firstWait.ConfigureAwait(false);
        firstStopwatch.Stop();
        firstStopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));

        var secondStopwatch = Stopwatch.StartNew();
        var secondWait = workSignal.WaitForWorkOrDelayAsync(TimeSpan.FromMinutes(1), cancellation.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(150), cancellation.Token).ConfigureAwait(false);
        await workSignal.OnCommittedAsync(cancellation.Token).ConfigureAwait(false);
        await secondWait.ConfigureAwait(false);
        secondStopwatch.Stop();
        secondStopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    ///     Verifies a staged inbox message is committed and signals the work listener when the unit of work commits.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task UseExistingConnection_WhenUnitOfWorkCommits_ShouldPersistAndSignalMessage()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        using var workSignal = new SqliteInboxWorkSignal();
        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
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
    ///     Verifies a staged inbox message disappears when the ambient unit of work rolls back.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task UseExistingConnection_WhenUnitOfWorkRollsBack_ShouldDiscardMessage()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var factory = _fixture.CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        var store = new SqliteInboxStore(factory);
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
    ///     Verifies a composed LiteBus host accepts and completes a command through the SQLite inbox store.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task ProcessPendingAsync_OverSqliteStorage_ShouldCompleteCommandEndToEnd()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var recorder = new SqliteInboxCommandRecorder();
        var services = new ServiceCollection();
        services.AddSingleton(recorder);

        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddCommands(builder =>
            {
                builder.Register<SqliteInboxCommand>();
                builder.Register<SqliteInboxCommandHandler>();
            });

            registry.AddInbox(inbox =>
            {
                inbox.UseSqliteStorage(sqlite =>
                {
                    sqlite.UseConnectionFactory(_fixture.CreateConnectionFactory());
                    sqlite.UseOptions(new SqliteInboxStoreOptions());
                    sqlite.DisableSchemaInitialization();
                });

                inbox.Contracts.Register<SqliteInboxCommand>("tests.commands.sqlite.ship");

                inbox.UseProcessorOptions(new InboxProcessorOptions
                {
                    BatchSize = 10,
                    LeaseOwner = "sqlite-inbox-e2e",
                    Retry = new RetryOptions { UseJitter = false }
                });

                inbox.UseInProcessDispatch();
            });
        });

        var provider = services.BuildServiceProvider();
        await using var configuredProvider = provider.ConfigureAwait(false);

        var inbox = provider.GetRequiredService<IInbox>();
        var orderId = Guid.NewGuid();
        await inbox.AcceptAsync(new SqliteInboxCommand
        {
            OrderId = orderId,
            IdempotencyKey = $"sqlite-inbox-e2e:{orderId}"
        }).ConfigureAwait(false);

        var processor = provider.GetRequiredService<IInboxProcessor>();
        var pass = await processor.ProcessPendingAsync().ConfigureAwait(false);

        pass.LeasedCount.Should().Be(1);
        recorder.Commands.Should().ContainSingle(command => command.OrderId == orderId);

        var diagnostics = provider.GetRequiredService<IInboxDiagnosticsStore>();
        var counts = await diagnostics.GetStatusCountsAsync().ConfigureAwait(false);
        counts[InboxStatus.Completed].Should().Be(1);
    }

    /// <summary>
    ///     Creates a pending envelope for one inbox row.
    /// </summary>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="createdAt">The creation timestamp.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <returns>A pending envelope.</returns>
    private static InboxEnvelope CreateEnvelope(
        Guid messageId,
        DateTimeOffset createdAt,
        string? idempotencyKey = null)
    {
        return new InboxEnvelope
        {
            Id = messageId,
            ContractName = "tests.commands.sqlite.ship",
            ContractVersion = 1,
            Payload = """{"orderId":"1"}""",
            CreatedAt = createdAt,
            AttemptCount = 0,
            Status = InboxStatus.Pending,
            IdempotencyKey = idempotencyKey ?? $"sqlite-inbox:{messageId:N}"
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
