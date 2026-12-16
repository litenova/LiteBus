using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.Sqlite;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Storage.Sqlite;
using LiteBus.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.Sqlite.Inbox;

/// <summary>
///     Verifies that <see cref="SqliteInboxStore" /> reads lease visibility, lease expiry, renewal, and fallback
///     terminal timestamps from an explicit <see cref="TimeProvider" />, and that the default and system clocks keep
///     ignoring a skewed caller timestamp.
/// </summary>
public sealed class SqliteInboxStoreTimeProviderTests
{
    /// <summary>
    ///     The fixed manual-clock instant used by every explicit-clock test. The instant sits far ahead of the wall
    ///     clock, so a store reading the wall clock leases visibility and expiry rows at the wrong manual instant.
    /// </summary>
    private static readonly DateTimeOffset ManualNow = new(2100, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     Verifies that an explicit clock hides a future-visible envelope until the clock passes visible-after, and
    ///     that the lease stamps expiry and last-attempted from that same clock.
    /// </summary>
    /// <returns>A task that completes when the visibility assertions finish.</returns>
    [Fact]
    public async Task LeasePendingAsync_WithExplicitClockAndFutureVisibleEnvelope_ShouldLeaseOnlyAfterClockPassesVisibleAfter()
    {
        var path = NewDatabasePath();
        var factory = CreateFactory(path);

        try
        {
            await SqliteInboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new ManualTimeProvider(ManualNow);
            var store = new SqliteInboxStore(factory, null, clock);
            var commandId = Guid.NewGuid();

            await store.EnqueueAsync(CreatePendingEnvelope(commandId, ManualNow) with
            {
                VisibleAfter = ManualNow.AddMinutes(10)
            }).ConfigureAwait(false);

            var hidden = await LeaseAsync(store, "worker-1", ManualNow, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            hidden.Should().BeEmpty();

            clock.Advance(TimeSpan.FromMinutes(11));

            var leased = await LeaseAsync(store, "worker-1", clock.GetUtcNow(), TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            leased.Should().ContainSingle();
            leased[0].Id.Should().Be(commandId);
            leased[0].LastAttemptedAt.Should().Be(ManualNow.AddMinutes(11));
            leased[0].LeaseExpiresAt.Should().Be(ManualNow.AddMinutes(12));
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that an explicit clock keeps an unexpired lease with its owner and reclaims it for another worker
    ///     only after the clock passes the stored lease expiry.
    /// </summary>
    /// <returns>A task that completes when the reclaim assertions finish.</returns>
    [Fact]
    public async Task LeasePendingAsync_WithExplicitClockExpiredLease_ShouldReclaimAfterClockPassesLeaseExpiry()
    {
        var path = NewDatabasePath();
        var factory = CreateFactory(path);

        try
        {
            await SqliteInboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new ManualTimeProvider(ManualNow);
            var store = new SqliteInboxStore(factory, null, clock);
            var commandId = Guid.NewGuid();

            await store.EnqueueAsync(CreatePendingEnvelope(commandId, ManualNow)).ConfigureAwait(false);

            var firstLease = await LeaseAsync(store, "worker-1", ManualNow, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            firstLease.Should().ContainSingle();

            var contested = await LeaseAsync(store, "worker-2", ManualNow, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            contested.Should().BeEmpty();

            clock.Advance(TimeSpan.FromMinutes(2));

            var reclaimed = await LeaseAsync(store, "worker-2", clock.GetUtcNow(), TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            reclaimed.Should().ContainSingle();
            reclaimed[0].Id.Should().Be(commandId);
            reclaimed[0].LeaseGeneration.Should().Be(firstLease[0].LeaseGeneration + 1);
            reclaimed[0].LeaseExpiresAt.Should().Be(ManualNow.AddMinutes(3));
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that lease renewal computes the new expiry from the explicit clock, so the renewed lease still
    ///     blocks other workers until the manual clock passes the renewed expiry.
    /// </summary>
    /// <returns>A task that completes when the renewal assertions finish.</returns>
    [Fact]
    public async Task RenewLeaseAsync_WithExplicitClock_ShouldExpireLeaseFromExplicitNow()
    {
        var path = NewDatabasePath();
        var factory = CreateFactory(path);

        try
        {
            await SqliteInboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new ManualTimeProvider(ManualNow);
            var store = new SqliteInboxStore(factory, null, clock);
            var commandId = Guid.NewGuid();

            await store.EnqueueAsync(CreatePendingEnvelope(commandId, ManualNow)).ConfigureAwait(false);

            var leased = await LeaseAsync(store, "worker-1", ManualNow, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            leased.Should().ContainSingle();

            clock.Advance(TimeSpan.FromMinutes(10));

            var renewed = await store.RenewLeaseAsync(new LeaseRenewalRequest(
                commandId,
                "worker-1",
                leased[0].LeaseGeneration,
                TimeSpan.FromMinutes(5),
                clock.GetUtcNow().AddMinutes(5))).ConfigureAwait(false);
            renewed.Should().BeTrue();

            clock.Advance(TimeSpan.FromMinutes(4));

            var contested = await LeaseAsync(store, "worker-2", clock.GetUtcNow(), TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            contested.Should().BeEmpty();

            clock.Advance(TimeSpan.FromMinutes(2));

            var reclaimed = await LeaseAsync(store, "worker-2", clock.GetUtcNow(), TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            reclaimed.Should().ContainSingle();
            reclaimed[0].Id.Should().Be(commandId);
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that terminal persists without caller timestamps stamp completed, first-failed, and dead-lettered
    ///     instants from the explicit clock.
    /// </summary>
    /// <returns>A task that completes when the terminal timestamp assertions finish.</returns>
    [Fact]
    public async Task PersistAsync_WithExplicitClockAndMissingTerminalTimestamps_ShouldStampFromExplicitNow()
    {
        var path = NewDatabasePath();
        var factory = CreateFactory(path);

        try
        {
            await SqliteInboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new ManualTimeProvider(ManualNow);
            var store = new SqliteInboxStore(factory, null, clock);
            var completedId = Guid.NewGuid();
            var failedId = Guid.NewGuid();
            var deadLetteredId = Guid.NewGuid();

            await store.EnqueueAsync(CreatePendingEnvelope(completedId, ManualNow)).ConfigureAwait(false);
            await store.EnqueueAsync(CreatePendingEnvelope(failedId, ManualNow.AddSeconds(1))).ConfigureAwait(false);
            await store.EnqueueAsync(CreatePendingEnvelope(deadLetteredId, ManualNow.AddSeconds(2))).ConfigureAwait(false);

            var leased = await LeaseAsync(store, "worker-1", ManualNow, TimeSpan.FromMinutes(5)).ConfigureAwait(false);
            leased.Should().HaveCount(3);

            clock.Advance(TimeSpan.FromMinutes(3));

            await store.PersistAsync(
            [
                leased[0].AsCompleted(),
                leased[1] with { Status = InboxStatus.Failed, FirstFailedAt = null, LastError = "transient failure" },
                leased[2] with { Status = InboxStatus.DeadLettered, FirstFailedAt = null, DeadLetteredAt = null, LastError = "exhausted retries" }
            ]).ConfigureAwait(false);

            var completed = await QuerySingleAsync(store, completedId).ConfigureAwait(false);
            completed.CompletedAt.Should().Be(ManualNow.AddMinutes(3));

            var failed = await QuerySingleAsync(store, failedId).ConfigureAwait(false);
            failed.FirstFailedAt.Should().Be(ManualNow.AddMinutes(3));

            var deadLettered = await QuerySingleAsync(store, deadLetteredId).ConfigureAwait(false);
            deadLettered.FirstFailedAt.Should().Be(ManualNow.AddMinutes(3));
            deadLettered.DeadLetteredAt.Should().Be(ManualNow.AddMinutes(3));
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that a store without an explicit clock ignores a skewed caller timestamp when leasing.
    /// </summary>
    /// <returns>A task that completes when the skew assertions finish.</returns>
    [Fact]
    public Task LeasePendingAsync_WithDefaultClockAndSkewedCallerNow_ShouldIgnoreCallerNow()
    {
        return AssertSystemClockIgnoresSkewedCallerNowAsync(timeProvider: null);
    }

    /// <summary>
    ///     Verifies that a store given <see cref="TimeProvider.System" /> explicitly keeps ignoring a skewed caller
    ///     timestamp when leasing.
    /// </summary>
    /// <returns>A task that completes when the skew assertions finish.</returns>
    [Fact]
    public Task LeasePendingAsync_WithSystemClockAndSkewedCallerNow_ShouldIgnoreCallerNow()
    {
        return AssertSystemClockIgnoresSkewedCallerNowAsync(TimeProvider.System);
    }

    /// <summary>
    ///     Verifies that the SQLite inbox module resolves <see cref="TimeProvider" /> from dependency injection, so a
    ///     registered manual clock drives lease visibility for every store role resolved from the container.
    /// </summary>
    /// <returns>A task that completes when the module assertions finish.</returns>
    [Fact]
    public async Task Module_WhenTimeProviderRegistered_ShouldLeaseByRegisteredClock()
    {
        var path = NewDatabasePath();
        var factory = CreateFactory(path);

        try
        {
            await SqliteInboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new ManualTimeProvider(ManualNow);

            var services = new ServiceCollection();
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));
                registry.AddInbox(inbox => inbox.UseSqliteStorage(sqlite =>
                {
                    sqlite.UseConnectionFactory(factory);
                    sqlite.DisableSchemaInitialization();
                }));
            });

            var provider = services.BuildServiceProvider();
            await using var configuredProvider = provider.ConfigureAwait(false);
            using var scope = provider.CreateScope();

            var store = scope.ServiceProvider.GetRequiredService<IInboxStore>();
            var leaseStore = scope.ServiceProvider.GetRequiredService<IInboxLeaseStore>();
            leaseStore.Should().BeSameAs(store);
            scope.ServiceProvider.GetRequiredService<SqliteInboxStore>().Should().BeSameAs(store);
            scope.ServiceProvider.GetRequiredService<SqliteInboxStoreRegistration>().Should().NotBeNull();

            var commandId = Guid.NewGuid();
            await store.EnqueueAsync(CreatePendingEnvelope(commandId, ManualNow) with
            {
                VisibleAfter = ManualNow.AddMinutes(10)
            }).ConfigureAwait(false);

            var hidden = await LeaseAsync(leaseStore, "worker-1", ManualNow, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            hidden.Should().BeEmpty();

            clock.Advance(TimeSpan.FromMinutes(11));

            var leased = await LeaseAsync(leaseStore, "worker-1", clock.GetUtcNow(), TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            leased.Should().ContainSingle();
            leased[0].LeaseExpiresAt.Should().Be(ManualNow.AddMinutes(12));
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that a transactional store created from a registration keeps the registration clock, so leasing
    ///     through the bound store stamps expiry from the explicit clock.
    /// </summary>
    /// <returns>A task that completes when the bound-store assertions finish.</returns>
    [Fact]
    public async Task CreateTransactionalStore_WithExplicitClock_ShouldLeaseByExplicitClock()
    {
        var path = NewDatabasePath();
        var factory = CreateFactory(path);

        try
        {
            await SqliteInboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new ManualTimeProvider(ManualNow);
            var store = new SqliteInboxStore(factory, null, clock);
            var commandId = Guid.NewGuid();

            await store.EnqueueAsync(CreatePendingEnvelope(commandId, ManualNow)).ConfigureAwait(false);

            var registration = new SqliteInboxStoreRegistration(factory, new SqliteInboxStoreOptions(), null, clock);
            var lease = await factory.OpenConnectionAsync().ConfigureAwait(false);
            await using (lease.ConfigureAwait(false))
            {
                using var transaction = lease.Connection.BeginTransaction(IsolationLevel.Serializable, deferred: false);
                var boundStore = (SqliteInboxStore) registration.CreateTransactionalStore(lease.Connection, transaction);

                var leased = await LeaseAsync(boundStore, "bound-worker", ManualNow, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
                leased.Should().ContainSingle();
                leased[0].LeaseExpiresAt.Should().Be(ManualNow.AddMinutes(1));

                await transaction.RollbackAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that the system clock path leases only the ready envelope and stamps expiry from the real clock
    ///     even when the lease request carries a timestamp ten years ahead.
    /// </summary>
    /// <param name="timeProvider">The clock supplied to the store, or <see langword="null" /> for the default store.</param>
    /// <returns>A task that completes when the skew assertions finish.</returns>
    private static async Task AssertSystemClockIgnoresSkewedCallerNowAsync(TimeProvider? timeProvider)
    {
        var path = NewDatabasePath();
        var factory = CreateFactory(path);

        try
        {
            await SqliteInboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var store = new SqliteInboxStore(factory, null, timeProvider);
            var readyId = Guid.NewGuid();
            var futureId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var skewedNow = now.AddYears(10);

            await store.EnqueueAsync(CreatePendingEnvelope(futureId, now.AddMinutes(-10)) with
            {
                VisibleAfter = now.AddHours(1)
            }).ConfigureAwait(false);
            await store.EnqueueAsync(CreatePendingEnvelope(readyId, now.AddMinutes(-9))).ConfigureAwait(false);

            var leased = await store.LeasePendingAsync(new InboxLeaseRequest
            {
                BatchSize = 1,
                LeaseOwner = "skewed-worker",
                Now = skewedNow,
                LeaseDuration = TimeSpan.FromMinutes(1)
            }).ConfigureAwait(false);

            leased.Should().ContainSingle();
            leased[0].Id.Should().Be(readyId);
            leased[0].LeaseExpiresAt.Should().NotBeNull();
            leased[0].LeaseExpiresAt.Should().BeBefore(skewedNow.AddYears(-1));
            leased[0].LeaseExpiresAt.Should().BeAfter(now);
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Leases pending envelopes through the lease role with the supplied request timestamp.
    /// </summary>
    /// <param name="store">The lease store role.</param>
    /// <param name="leaseOwner">The worker claiming the lease.</param>
    /// <param name="requestedNow">The caller timestamp carried by the lease request.</param>
    /// <param name="leaseDuration">The lease duration stamped on leased rows.</param>
    /// <returns>The leased envelopes.</returns>
    private static async Task<IReadOnlyList<InboxEnvelope>> LeaseAsync(
        IInboxLeaseStore store,
        string leaseOwner,
        DateTimeOffset requestedNow,
        TimeSpan leaseDuration)
    {
        return await store.LeasePendingAsync(new InboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = leaseOwner,
            Now = requestedNow,
            LeaseDuration = leaseDuration
        }).ConfigureAwait(false);
    }

    /// <summary>
    ///     Reads the single stored envelope for a message identifier.
    /// </summary>
    /// <param name="store">The store queried for the envelope.</param>
    /// <param name="messageId">The message identifier to read.</param>
    /// <returns>The stored envelope.</returns>
    private static async Task<InboxEnvelope> QuerySingleAsync(SqliteInboxStore store, Guid messageId)
    {
        var page = await store.QueryAsync(
            new InboxMessageFilter { MessageId = messageId },
            new InboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        page.Items.Should().ContainSingle();
        return page.Items[0];
    }

    /// <summary>
    ///     Creates a pending envelope for storage tests.
    /// </summary>
    /// <param name="commandId">The command identifier.</param>
    /// <param name="createdAt">The storage timestamp.</param>
    /// <returns>A pending envelope ready for append.</returns>
    private static InboxEnvelope CreatePendingEnvelope(Guid commandId, DateTimeOffset createdAt)
    {
        return new InboxEnvelope
        {
            Id = commandId,
            ContractName = "tests.commands.ship",
            ContractVersion = 1,
            Payload = "{\"orderId\":\"1\"}",
            CreatedAt = createdAt,
            AttemptCount = 0,
            Status = InboxStatus.Pending,
            IdempotencyKey = $"ship:{commandId:N}"
        };
    }

    /// <summary>
    ///     Creates a WAL-backed connection factory for a temporary database file.
    /// </summary>
    /// <param name="path">The database file path.</param>
    /// <returns>The connection factory.</returns>
    private static SqliteConnectionFactory CreateFactory(string path)
    {
        return new SqliteConnectionFactory(
            $"Data Source={path}",
            new SqlitePragmaOptions
            {
                JournalMode = SqliteJournalMode.Wal,
                SynchronousMode = SqliteSynchronousMode.Normal,
                BusyTimeoutMs = 15_000
            });
    }

    /// <summary>
    ///     Creates a unique path for a temporary SQLite database file.
    /// </summary>
    /// <returns>The absolute path of the temporary database.</returns>
    private static string NewDatabasePath()
    {
        return Path.Combine(Path.GetTempPath(), $"litebus-sqlite-inbox-clock-{Guid.NewGuid():N}.db");
    }

    /// <summary>
    ///     Removes a temporary SQLite database and its WAL sidecar files.
    /// </summary>
    /// <param name="path">The path of the main database file.</param>
    private static void DeleteDatabase(string path)
    {
        SqliteConnection.ClearAllPools();

        string[] candidates = [path, $"{path}-wal", $"{path}-shm"];

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                File.Delete(candidate);
            }
        }
    }
}
