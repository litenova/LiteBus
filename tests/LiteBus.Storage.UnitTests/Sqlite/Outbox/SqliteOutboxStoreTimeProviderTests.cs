using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.Sqlite;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.Sqlite.Outbox;

/// <summary>
///     Verifies that <see cref="SqliteOutboxStore" /> leases, renews, and stamps terminal rows from an explicit
///     <see cref="TimeProvider" /> when one is supplied, and from the system clock otherwise.
/// </summary>
public sealed class SqliteOutboxStoreTimeProviderTests
{
    /// <summary>
    ///     The fixed instant reported by the mutable test clock at the start of each scenario.
    /// </summary>
    private static readonly DateTimeOffset BaseTime = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     Verifies that lease visibility and lease stamps follow the explicit clock, so a row whose retry time is
    ///     still ahead on that clock is not leased until the clock advances past it.
    /// </summary>
    /// <returns>A task that completes when both lease attempts have been exercised.</returns>
    [Fact]
    public async Task LeasePending_WithExplicitClock_LeasesOnlyAfterVisibleAfterAndStampsLeaseFromClock()
    {
        var path = NewDatabasePath();
        var factory = new SqliteConnectionFactory($"Data Source={path}");

        try
        {
            await SqliteOutboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new MutableTimeProvider(BaseTime);
            var store = new SqliteOutboxStore(factory, timeProvider: clock);
            var messageId = Guid.NewGuid();
            await store.AddAsync(CreatePendingEnvelope(messageId, BaseTime, BaseTime.AddMinutes(10))).ConfigureAwait(false);

            var early = await store.LeasePendingAsync(new OutboxLeaseRequest
            {
                BatchSize = 10,
                LeaseOwner = "publisher-1",
                Now = BaseTime.AddDays(1),
                LeaseDuration = TimeSpan.FromMinutes(5)
            }).ConfigureAwait(false);

            early.Should().BeEmpty();

            clock.UtcNowValue = BaseTime.AddMinutes(11);
            var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
            {
                BatchSize = 10,
                LeaseOwner = "publisher-1",
                Now = BaseTime,
                LeaseDuration = TimeSpan.FromMinutes(5)
            }).ConfigureAwait(false);

            var envelope = leased.Should().ContainSingle().Which;
            envelope.Id.Should().Be(messageId);
            envelope.LastAttemptedAt.Should().Be(clock.UtcNowValue);
            envelope.LeaseExpiresAt.Should().Be(clock.UtcNowValue.AddMinutes(5));
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that the tenant capped lease path also reads the explicit clock for visibility and expiry.
    /// </summary>
    /// <returns>A task that completes when the capped lease has been exercised.</returns>
    [Fact]
    public async Task LeasePending_WithExplicitClockAndTenantCap_UsesClock()
    {
        var path = NewDatabasePath();
        var factory = new SqliteConnectionFactory($"Data Source={path}");

        try
        {
            await SqliteOutboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new MutableTimeProvider(BaseTime);
            var store = new SqliteOutboxStore(factory, timeProvider: clock);
            await store.AddAsync(CreatePendingEnvelope(Guid.NewGuid(), BaseTime, BaseTime.AddMinutes(10))).ConfigureAwait(false);
            await store.AddAsync(CreatePendingEnvelope(Guid.NewGuid(), BaseTime.AddSeconds(1), BaseTime.AddMinutes(10))).ConfigureAwait(false);

            var capped = new OutboxLeaseRequest
            {
                BatchSize = 10,
                LeaseOwner = "publisher-1",
                Now = BaseTime,
                LeaseDuration = TimeSpan.FromMinutes(5),
                MaxPerTenant = 1
            };

            var early = await store.LeasePendingAsync(capped).ConfigureAwait(false);
            early.Should().BeEmpty();

            clock.UtcNowValue = BaseTime.AddMinutes(10);
            var leased = await store.LeasePendingAsync(capped).ConfigureAwait(false);

            leased.Should().ContainSingle();
            leased[0].LeaseExpiresAt.Should().Be(clock.UtcNowValue.AddMinutes(5));
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that a targeted lease stamps the attempt and expiry from the explicit clock.
    /// </summary>
    /// <returns>A task that completes when the targeted lease has been exercised.</returns>
    [Fact]
    public async Task LeaseById_WithExplicitClock_StampsLeaseFromClock()
    {
        var path = NewDatabasePath();
        var factory = new SqliteConnectionFactory($"Data Source={path}");

        try
        {
            await SqliteOutboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new MutableTimeProvider(BaseTime);
            var store = new SqliteOutboxStore(factory, timeProvider: clock);
            var messageId = Guid.NewGuid();
            await store.AddAsync(CreatePendingEnvelope(messageId, BaseTime)).ConfigureAwait(false);

            var leased = await store.LeaseByIdAsync(new OutboxTargetedLeaseRequest
            {
                MessageIds = [messageId],
                LeaseOwner = "publisher-1",
                Now = BaseTime.AddYears(1),
                LeaseDuration = TimeSpan.FromMinutes(7)
            }).ConfigureAwait(false);

            var envelope = leased.Should().ContainSingle().Which;
            envelope.LastAttemptedAt.Should().Be(BaseTime);
            envelope.LeaseExpiresAt.Should().Be(BaseTime.AddMinutes(7));
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that lease renewal extends the expiry from the explicit clock instead of the requested expiry.
    /// </summary>
    /// <returns>A task that completes when the renewal has been exercised.</returns>
    [Fact]
    public async Task RenewLease_WithExplicitClock_ExtendsExpiryFromClock()
    {
        var path = NewDatabasePath();
        var factory = new SqliteConnectionFactory($"Data Source={path}");

        try
        {
            await SqliteOutboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new MutableTimeProvider(BaseTime);
            var store = new SqliteOutboxStore(factory, timeProvider: clock);
            var messageId = Guid.NewGuid();
            await store.AddAsync(CreatePendingEnvelope(messageId, BaseTime)).ConfigureAwait(false);

            var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
            {
                BatchSize = 1,
                LeaseOwner = "publisher-1",
                Now = BaseTime,
                LeaseDuration = TimeSpan.FromMinutes(5)
            }).ConfigureAwait(false);

            var envelope = leased.Should().ContainSingle().Which;
            clock.UtcNowValue = BaseTime.AddMinutes(4);

            var renewed = await store.RenewLeaseAsync(new LeaseRenewalRequest(
                messageId,
                "publisher-1",
                envelope.LeaseGeneration,
                TimeSpan.FromMinutes(10),
                BaseTime.AddYears(5))).ConfigureAwait(false);

            renewed.Should().BeTrue();

            var stored = await QuerySingleAsync(store, messageId).ConfigureAwait(false);
            stored.LeaseExpiresAt.Should().Be(clock.UtcNowValue.AddMinutes(10));
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that fallback published, first failed, and dead lettered timestamps come from the explicit clock
    ///     when the persisted envelope leaves them unset.
    /// </summary>
    /// <returns>A task that completes when the terminal persists have been exercised.</returns>
    [Fact]
    public async Task Persist_WithExplicitClock_UsesClockForFallbackTerminalTimestamps()
    {
        var path = NewDatabasePath();
        var factory = new SqliteConnectionFactory($"Data Source={path}");

        try
        {
            await SqliteOutboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var clock = new MutableTimeProvider(BaseTime);
            var store = new SqliteOutboxStore(factory, timeProvider: clock);
            var publishedId = Guid.NewGuid();
            var failedId = Guid.NewGuid();
            var deadLetteredId = Guid.NewGuid();
            await store.AddAsync(CreatePendingEnvelope(publishedId, BaseTime)).ConfigureAwait(false);
            await store.AddAsync(CreatePendingEnvelope(failedId, BaseTime.AddSeconds(1))).ConfigureAwait(false);
            await store.AddAsync(CreatePendingEnvelope(deadLetteredId, BaseTime.AddSeconds(2))).ConfigureAwait(false);

            var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
            {
                BatchSize = 10,
                LeaseOwner = "publisher-1",
                Now = BaseTime,
                LeaseDuration = TimeSpan.FromMinutes(5)
            }).ConfigureAwait(false);

            leased.Should().HaveCount(3);
            var persistTime = BaseTime.AddMinutes(30);
            clock.UtcNowValue = persistTime;

            var published = leased.Single(envelope => envelope.Id == publishedId) with
            {
                Status = OutboxStatus.Published,
                PublishedAt = null
            };
            var failed = leased.Single(envelope => envelope.Id == failedId) with
            {
                Status = OutboxStatus.Failed,
                FirstFailedAt = null,
                LastError = "boom"
            };
            var deadLettered = leased.Single(envelope => envelope.Id == deadLetteredId) with
            {
                Status = OutboxStatus.DeadLettered,
                FirstFailedAt = null,
                DeadLetteredAt = null,
                LastError = "boom"
            };

            await store.PersistAsync([published, failed, deadLettered]).ConfigureAwait(false);

            var storedPublished = await QuerySingleAsync(store, publishedId).ConfigureAwait(false);
            storedPublished.PublishedAt.Should().Be(persistTime);

            var storedFailed = await QuerySingleAsync(store, failedId).ConfigureAwait(false);
            storedFailed.FirstFailedAt.Should().Be(persistTime);

            var storedDeadLettered = await QuerySingleAsync(store, deadLetteredId).ConfigureAwait(false);
            storedDeadLettered.FirstFailedAt.Should().Be(persistTime);
            storedDeadLettered.DeadLetteredAt.Should().Be(persistTime);
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Verifies that a store without an explicit clock ignores a skewed caller timestamp and leases only the
    ///     row that is visible on the system clock.
    /// </summary>
    /// <returns>A task that completes when the skewed lease has been exercised.</returns>
    [Fact]
    public Task LeasePending_WithSystemClock_IgnoresSkewedCallerNow()
    {
        return AssertSystemClockIgnoresSkewAsync(timeProvider: null);
    }

    /// <summary>
    ///     Verifies that explicitly supplying the system clock keeps the same skew protection as supplying none.
    /// </summary>
    /// <returns>A task that completes when the skewed lease has been exercised.</returns>
    [Fact]
    public Task LeasePending_WithExplicitSystemClock_IgnoresSkewedCallerNow()
    {
        return AssertSystemClockIgnoresSkewAsync(TimeProvider.System);
    }

    /// <summary>
    ///     Verifies that the SQLite outbox module resolves the registered <see cref="TimeProvider" /> from
    ///     dependency injection and passes that clock to the store it registers.
    /// </summary>
    /// <returns>A task that completes when the module resolved lease has been exercised.</returns>
    [Fact]
    public async Task Module_WithRegisteredTimeProvider_StoreLeasesFromThatClock()
    {
        var path = NewDatabasePath();
        var clock = new MutableTimeProvider(BaseTime);

        try
        {
            using (var setupFactory = new SqliteConnectionFactory($"Data Source={path}"))
            {
                await SqliteOutboxSchema.EnsureAsync(setupFactory).ConfigureAwait(false);
            }

            var services = new ServiceCollection();
            services.AddSingleton<TimeProvider>(clock);
            services.AddLiteBus(registry =>
            {
                registry.AddMessaging(_ => { });
                registry.AddOutbox(outbox => outbox.UseSqliteStorage(sqlite =>
                    sqlite.UseConnectionString($"Data Source={path}")));
            });

            await using var provider = services.BuildServiceProvider();
            var writer = provider.GetRequiredService<IOutboxStore>();
            var leaseStore = provider.GetRequiredService<IOutboxLeaseStore>();
            leaseStore.Should().BeSameAs(writer);

            var messageId = Guid.NewGuid();
            await writer.AddAsync(CreatePendingEnvelope(messageId, BaseTime, BaseTime.AddMinutes(10))).ConfigureAwait(false);

            var early = await leaseStore.LeasePendingAsync(new OutboxLeaseRequest
            {
                BatchSize = 10,
                LeaseOwner = "publisher-1",
                Now = BaseTime.AddDays(1),
                LeaseDuration = TimeSpan.FromMinutes(5)
            }).ConfigureAwait(false);

            early.Should().BeEmpty();

            clock.UtcNowValue = BaseTime.AddMinutes(11);
            var leased = await leaseStore.LeasePendingAsync(new OutboxLeaseRequest
            {
                BatchSize = 10,
                LeaseOwner = "publisher-1",
                Now = BaseTime,
                LeaseDuration = TimeSpan.FromMinutes(5)
            }).ConfigureAwait(false);

            var envelope = leased.Should().ContainSingle().Which;
            envelope.Id.Should().Be(messageId);
            envelope.LeaseExpiresAt.Should().Be(clock.UtcNowValue.AddMinutes(5));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Runs the skewed caller timestamp scenario against a store built with the given clock.
    /// </summary>
    /// <param name="timeProvider">The clock supplied to the store, or <see langword="null" /> for none.</param>
    /// <returns>A task that completes when the skewed lease has been exercised.</returns>
    private static async Task AssertSystemClockIgnoresSkewAsync(TimeProvider? timeProvider)
    {
        var path = NewDatabasePath();
        var factory = new SqliteConnectionFactory($"Data Source={path}");

        try
        {
            await SqliteOutboxSchema.EnsureAsync(factory).ConfigureAwait(false);
            var store = new SqliteOutboxStore(factory, timeProvider: timeProvider);
            var futureId = Guid.NewGuid();
            var readyId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var skewedNow = now.AddYears(10);

            await store.AddAsync(CreatePendingEnvelope(futureId, now, now.AddHours(1))).ConfigureAwait(false);
            await store.AddAsync(CreatePendingEnvelope(readyId, now.AddSeconds(1))).ConfigureAwait(false);

            var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
            {
                BatchSize = 10,
                LeaseOwner = "skewed-publisher",
                Now = skewedNow,
                LeaseDuration = TimeSpan.FromMinutes(1)
            }).ConfigureAwait(false);

            leased.Should().ContainSingle();
            leased[0].Id.Should().Be(readyId);
            leased[0].LeaseExpiresAt.Should().NotBeNull();
            leased[0].LeaseExpiresAt!.Value.Should().BeBefore(skewedNow.AddYears(-1));
        }
        finally
        {
            await factory.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            DeleteDatabase(path);
        }
    }

    /// <summary>
    ///     Creates a pending envelope for storage.
    /// </summary>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="createdAt">The creation timestamp.</param>
    /// <param name="visibleAfter">The optional visibility timestamp.</param>
    /// <returns>The pending envelope.</returns>
    private static OutboxEnvelope CreatePendingEnvelope(Guid messageId, DateTimeOffset createdAt, DateTimeOffset? visibleAfter = null)
    {
        return new OutboxEnvelope
        {
            Id = messageId,
            ContractName = "tests.events.submitted",
            ContractVersion = 1,
            Payload = "{\"orderId\":\"1\"}",
            CreatedAt = createdAt,
            VisibleAfter = visibleAfter,
            Status = OutboxStatus.Pending,
            AttemptCount = 0
        };
    }

    /// <summary>
    ///     Queries one stored envelope by message identifier.
    /// </summary>
    /// <param name="store">The store to query.</param>
    /// <param name="messageId">The message identifier.</param>
    /// <returns>The stored envelope.</returns>
    private static async Task<OutboxEnvelope> QuerySingleAsync(SqliteOutboxStore store, Guid messageId)
    {
        var page = await store.QueryAsync(
            new OutboxMessageFilter { MessageId = messageId },
            new OutboxMessagePageRequest { PageSize = 1 }).ConfigureAwait(false);

        return page.Items.Should().ContainSingle().Which;
    }

    /// <summary>
    ///     Creates a unique temporary database file path.
    /// </summary>
    /// <returns>The database file path.</returns>
    private static string NewDatabasePath()
    {
        return Path.Combine(Path.GetTempPath(), $"litebus-sqlite-outbox-timeprovider-{Guid.NewGuid():N}.db");
    }

    /// <summary>
    ///     Deletes a database file together with its WAL and shared memory sidecars.
    /// </summary>
    /// <param name="path">The database file path.</param>
    private static void DeleteDatabase(string path)
    {
        string[] paths = [path, $"{path}-wal", $"{path}-shm"];
        foreach (var candidate in paths)
        {
            if (File.Exists(candidate))
            {
                File.Delete(candidate);
            }
        }
    }

    /// <summary>
    ///     A <see cref="TimeProvider" /> whose current instant a test can set directly.
    /// </summary>
    private sealed class MutableTimeProvider : TimeProvider
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="MutableTimeProvider" /> class.
        /// </summary>
        /// <param name="utcNow">The initial current instant.</param>
        public MutableTimeProvider(DateTimeOffset utcNow)
        {
            UtcNowValue = utcNow;
        }

        /// <summary>
        ///     Gets or sets the current instant reported by this clock.
        /// </summary>
        public DateTimeOffset UtcNowValue { get; set; }

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow()
        {
            return UtcNowValue;
        }
    }
}
