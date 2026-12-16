using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.EntityFrameworkCore;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Inbox;

/// <summary>
///     Verifies that an explicit <see cref="TimeProvider" /> drives inbox lease visibility, lease renewal, and
///     fallback terminal timestamps.
/// </summary>
public sealed class EfCoreInboxStoreExplicitClockTests
{
    /// <summary>
    ///     Confirms leasing uses the explicit clock for visibility and expiry instead of the caller timestamp.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_WithExplicitClock_ShouldUseClockForVisibilityAndExpiry()
    {
        var databaseName = Guid.NewGuid().ToString("N");
        var fakeNow = new DateTimeOffset(2030, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(fakeNow);
        var visibleId = Guid.NewGuid();
        var futureId = Guid.NewGuid();

        var explicitStore = CreateStore(databaseName, clock);
        await explicitStore.AddAsync(CreatePendingEnvelope(visibleId, fakeNow.AddHours(-2), fakeNow.AddMinutes(-1))).ConfigureAwait(false);
        await explicitStore.AddAsync(CreatePendingEnvelope(futureId, fakeNow.AddHours(-2), fakeNow.AddHours(1))).ConfigureAwait(false);

        var skewedNow = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var controlStore = CreateStore(databaseName);
        var controlLeased = await controlStore.LeasePendingAsync(new InboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "control-worker",
            Now = skewedNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);
        controlLeased.Should().BeEmpty();

        var leased = await explicitStore.LeasePendingAsync(new InboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "worker-1",
            Now = skewedNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle();
        leased[0].Id.Should().Be(visibleId);
        leased[0].LeaseExpiresAt.Should().Be(fakeNow.AddMinutes(5));
    }

    /// <summary>
    ///     Confirms lease renewal derives the expiry from the explicit clock instead of the requested expiry.
    /// </summary>
    [Fact]
    public async Task RenewLeaseAsync_WithExplicitClock_ShouldUseClockPlusLeaseDuration()
    {
        var databaseName = Guid.NewGuid().ToString("N");
        var fakeNow = new DateTimeOffset(2030, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(fakeNow);
        var store = CreateStore(databaseName, clock);
        var messageId = Guid.NewGuid();

        await store.AddAsync(CreatePendingEnvelope(messageId, fakeNow.AddHours(-1), null)).ConfigureAwait(false);
        var leased = (await store.LeasePendingAsync(new InboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "worker-1",
            Now = fakeNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false)).Single();

        var renewed = await store.RenewLeaseAsync(new LeaseRenewalRequest(
            leased.Id,
            "worker-1",
            leased.LeaseGeneration,
            TimeSpan.FromMinutes(10),
            new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero))).ConfigureAwait(false);

        renewed.Should().BeTrue();

        var stored = await QuerySingleAsync(store, messageId).ConfigureAwait(false);
        stored.LeaseExpiresAt.Should().Be(fakeNow.AddMinutes(10));
    }

    /// <summary>
    ///     Confirms a completed persist without a completion timestamp uses the explicit clock as the fallback.
    /// </summary>
    [Fact]
    public async Task PersistAsync_CompletedWithoutTimestamp_WithExplicitClock_ShouldUseClock()
    {
        var databaseName = Guid.NewGuid().ToString("N");
        var fakeNow = new DateTimeOffset(2031, 3, 2, 9, 30, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(fakeNow);
        var store = CreateStore(databaseName, clock);
        var messageId = Guid.NewGuid();

        await store.AddAsync(CreatePendingEnvelope(messageId, fakeNow.AddHours(-1), null)).ConfigureAwait(false);
        var leased = (await store.LeasePendingAsync(new InboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "worker-1",
            Now = fakeNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false)).Single();

        var result = await store.PersistAsync([leased with { Status = InboxStatus.Completed, CompletedAt = null }]).ConfigureAwait(false);

        result.AppliedCount.Should().Be(1);

        var stored = await QuerySingleAsync(store, messageId).ConfigureAwait(false);
        stored.Status.Should().Be(InboxStatus.Completed);
        stored.CompletedAt.Should().Be(fakeNow);
    }

    /// <summary>
    ///     Confirms a dead-letter persist without a dead-letter timestamp uses the explicit clock as the fallback.
    /// </summary>
    [Fact]
    public async Task PersistAsync_DeadLetteredWithoutTimestamp_WithExplicitClock_ShouldUseClock()
    {
        var databaseName = Guid.NewGuid().ToString("N");
        var fakeNow = new DateTimeOffset(2031, 3, 2, 9, 30, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(fakeNow);
        var store = CreateStore(databaseName, clock);
        var messageId = Guid.NewGuid();

        await store.AddAsync(CreatePendingEnvelope(messageId, fakeNow.AddHours(-1), null)).ConfigureAwait(false);
        var leased = (await store.LeasePendingAsync(new InboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "worker-1",
            Now = fakeNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false)).Single();

        var result = await store.PersistAsync([leased with { Status = InboxStatus.DeadLettered, DeadLetteredAt = null, LastError = "boom" }]).ConfigureAwait(false);

        result.AppliedCount.Should().Be(1);

        var stored = await QuerySingleAsync(store, messageId).ConfigureAwait(false);
        stored.Status.Should().Be(InboxStatus.DeadLettered);
        stored.DeadLetteredAt.Should().Be(fakeNow);
    }

    /// <summary>
    ///     Confirms the storage module passes the registered <see cref="TimeProvider" /> to the store.
    /// </summary>
    [Fact]
    public async Task Module_WithRegisteredTimeProvider_ShouldLeaseUsingThatClock()
    {
        var databaseName = Guid.NewGuid().ToString("N");
        var fakeNow = new DateTimeOffset(2032, 1, 10, 8, 0, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(fakeNow);
        var messageId = Guid.NewGuid();

        var provider = new ServiceCollection()
            .AddDbContextFactory<ClockModuleInboxDbContext>(options => options.UseInMemoryDatabase(databaseName))
            .AddLiteBus(registry =>
            {
                registry.AddMessaging(messaging => messaging.UseTimeProvider(clock));

                registry.AddInbox(inbox => inbox.UseEntityFrameworkCoreStorage(builder =>
                    builder.UseDbContext<ClockModuleInboxDbContext>()));
            })
            .BuildServiceProvider();

        await using (provider.ConfigureAwait(false))
        {
            var store = provider.GetRequiredService<EfCoreInboxStore>();
            await store.AddAsync(CreatePendingEnvelope(messageId, fakeNow.AddHours(-1), fakeNow.AddMinutes(-5))).ConfigureAwait(false);

            var leased = await store.LeasePendingAsync(new InboxLeaseRequest
            {
                BatchSize = 1,
                LeaseOwner = "worker-1",
                Now = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
                LeaseDuration = TimeSpan.FromMinutes(15)
            }).ConfigureAwait(false);

            leased.Should().ContainSingle();
            leased[0].Id.Should().Be(messageId);
            leased[0].LeaseExpiresAt.Should().Be(fakeNow.AddMinutes(15));
        }
    }

    /// <summary>
    ///     Creates an EF Core inbox store backed by one isolated in-memory database.
    /// </summary>
    /// <param name="databaseName">The isolated database name.</param>
    /// <param name="timeProvider">The optional explicit clock.</param>
    /// <returns>The inbox store.</returns>
    private static EfCoreInboxStore CreateStore(string databaseName, TimeProvider? timeProvider = null)
    {
        return new EfCoreInboxStore(
            _ => Task.FromResult<IInboxDbContext>(CreateContext(databaseName)),
            new EntityFrameworkCoreInboxStoreOptions(),
            timeProvider);
    }

    /// <summary>
    ///     Creates a configured inbox database context.
    /// </summary>
    /// <param name="databaseName">The isolated database name.</param>
    /// <returns>The database context.</returns>
    private static ClockInboxDbContext CreateContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ClockInboxDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        var context = new ClockInboxDbContext(options);
        context.Database.EnsureCreated();
        return context;
    }

    /// <summary>
    ///     Creates one pending inbox envelope.
    /// </summary>
    /// <param name="messageId">The message identifier.</param>
    /// <param name="createdAt">The creation timestamp.</param>
    /// <param name="visibleAfter">The visibility timestamp, or <see langword="null" /> for immediate visibility.</param>
    /// <returns>The pending envelope.</returns>
    private static InboxEnvelope CreatePendingEnvelope(Guid messageId, DateTimeOffset createdAt, DateTimeOffset? visibleAfter)
    {
        return new InboxEnvelope
        {
            Id = messageId,
            ContractName = "tests.commands.ship",
            ContractVersion = 1,
            Payload = "{}",
            CreatedAt = createdAt,
            VisibleAfter = visibleAfter,
            AttemptCount = 0,
            Status = InboxStatus.Pending
        };
    }

    /// <summary>
    ///     Queries one stored envelope by message identifier.
    /// </summary>
    /// <param name="store">The inbox store.</param>
    /// <param name="messageId">The message identifier.</param>
    /// <returns>The stored envelope.</returns>
    private static async Task<InboxEnvelope> QuerySingleAsync(EfCoreInboxStore store, Guid messageId)
    {
        var page = await store.QueryAsync(
            new InboxMessageFilter { MessageId = messageId },
            new InboxMessagePageRequest { PageSize = 10 }).ConfigureAwait(false);

        page.Items.Should().ContainSingle();

        return page.Items.Single();
    }

    /// <summary>
    ///     Test database context that exposes inbox messages.
    /// </summary>
    private sealed class ClockInboxDbContext : DbContext, IInboxDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="ClockInboxDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public ClockInboxDbContext(DbContextOptions<ClockInboxDbContext> options)
            : base(options)
        {
        }

        /// <inheritdoc />
        public DbSet<InboxMessageEntity> InboxMessages => Set<InboxMessageEntity>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration();
        }
    }

    /// <summary>
    ///     Test database context used by the dependency injection clock test.
    /// </summary>
    private sealed class ClockModuleInboxDbContext : DbContext, IInboxDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="ClockModuleInboxDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public ClockModuleInboxDbContext(DbContextOptions<ClockModuleInboxDbContext> options)
            : base(options)
        {
        }

        /// <inheritdoc />
        public DbSet<InboxMessageEntity> InboxMessages => Set<InboxMessageEntity>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration();
        }
    }
}
