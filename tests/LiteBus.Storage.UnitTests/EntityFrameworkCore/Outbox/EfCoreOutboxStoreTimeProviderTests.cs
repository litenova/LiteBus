using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Storage.EntityFrameworkCore;
using LiteBus.Testing;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Outbox;

/// <summary>
///     Verifies that an explicit <see cref="TimeProvider" /> governs EF Core outbox lease timestamps while the
///     default clock keeps the existing request and database clock behavior.
/// </summary>
public sealed class EfCoreOutboxStoreTimeProviderTests
{
    /// <summary>
    ///     The fixed instant every explicit-clock test starts from.
    /// </summary>
    private static readonly DateTimeOffset ClockNow = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     Confirms leasing compares visibility and computes expiry from the explicit clock, not the skewed
    ///     request timestamp, until the explicit clock advances past the visibility instant.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_with_explicit_clock_ignores_skewed_request_now()
    {
        var clock = new ManualTimeProvider(ClockNow);
        var (store, _) = CreateStore(clock);
        var readyId = Guid.NewGuid();
        var futureId = Guid.NewGuid();

        await store.AddAsync(CreateEnvelope(readyId, visibleAfter: null)).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(futureId, ClockNow.AddHours(1))).ConfigureAwait(false);

        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "clock-worker",
            Now = ClockNow.AddYears(10),
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle(envelope => envelope.Id == readyId);
        leased[0].LeaseExpiresAt.Should().Be(ClockNow.AddMinutes(5));

        clock.Advance(TimeSpan.FromHours(2));

        var leasedAfterAdvance = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "clock-worker",
            Now = ClockNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leasedAfterAdvance.Should().ContainSingle(envelope => envelope.Id == futureId);
        leasedAfterAdvance[0].LeaseExpiresAt.Should().Be(ClockNow.AddHours(2).AddMinutes(5));
    }

    /// <summary>
    ///     Confirms lease renewal computes the new expiry from the explicit clock plus the lease duration,
    ///     ignoring the requested expiry recorded on the renewal request.
    /// </summary>
    [Fact]
    public async Task RenewLeaseAsync_with_explicit_clock_uses_clock_plus_lease_duration()
    {
        var clock = new ManualTimeProvider(ClockNow);
        var (store, context) = CreateStore(clock);
        var messageId = Guid.NewGuid();

        await store.AddAsync(CreateEnvelope(messageId, visibleAfter: null)).ConfigureAwait(false);

        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "clock-worker",
            Now = ClockNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        var renewed = await store.RenewLeaseAsync(new LeaseRenewalRequest(
            messageId,
            "clock-worker",
            leased[0].LeaseGeneration,
            TimeSpan.FromMinutes(7),
            ClockNow.AddYears(1))).ConfigureAwait(false);

        renewed.Should().BeTrue();
        var stored = await context.OutboxMessages.AsNoTracking().SingleAsync().ConfigureAwait(false);
        stored.LeaseExpiresAt.Should().Be(ClockNow.AddMinutes(7));
    }

    /// <summary>
    ///     Confirms terminal persists stamp missing published and dead-lettered instants from the explicit clock.
    /// </summary>
    [Fact]
    public async Task PersistAsync_with_explicit_clock_stamps_terminal_fallbacks_from_clock()
    {
        var clock = new ManualTimeProvider(ClockNow);
        var (store, context) = CreateStore(clock);
        var publishedId = Guid.NewGuid();
        var deadLetteredId = Guid.NewGuid();

        await store.AddAsync(CreateEnvelope(publishedId, visibleAfter: null)).ConfigureAwait(false);
        await store.AddAsync(CreateEnvelope(deadLetteredId, visibleAfter: null)).ConfigureAwait(false);

        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 10,
            LeaseOwner = "clock-worker",
            Now = ClockNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        var published = leased.Single(envelope => envelope.Id == publishedId) with
        {
            Status = OutboxStatus.Published,
            PublishedAt = null
        };
        var deadLettered = leased.Single(envelope => envelope.Id == deadLetteredId) with
        {
            Status = OutboxStatus.DeadLettered,
            DeadLetteredAt = null,
            LastError = "boom"
        };

        await store.PersistAsync([published, deadLettered]).ConfigureAwait(false);

        var storedPublished = await context.OutboxMessages.AsNoTracking()
            .SingleAsync(message => message.Id == publishedId).ConfigureAwait(false);
        var storedDeadLettered = await context.OutboxMessages.AsNoTracking()
            .SingleAsync(message => message.Id == deadLetteredId).ConfigureAwait(false);

        storedPublished.PublishedAt.Should().Be(ClockNow);
        storedDeadLettered.DeadLetteredAt.Should().Be(ClockNow);
    }

    /// <summary>
    ///     Confirms <see cref="TimeProvider.System" /> is not an explicit clock: the in-memory provider keeps
    ///     honoring the request timestamp exactly as before.
    /// </summary>
    [Fact]
    public async Task LeasePendingAsync_with_system_clock_preserves_request_now()
    {
        var (store, _) = CreateStore(TimeProvider.System);
        var messageId = Guid.NewGuid();
        var requestNow = DateTimeOffset.UtcNow.AddHours(2);

        await store.AddAsync(CreateEnvelope(messageId, DateTimeOffset.UtcNow.AddHours(1))).ConfigureAwait(false);

        var leased = await store.LeasePendingAsync(new OutboxLeaseRequest
        {
            BatchSize = 1,
            LeaseOwner = "clock-worker",
            Now = requestNow,
            LeaseDuration = TimeSpan.FromMinutes(5)
        }).ConfigureAwait(false);

        leased.Should().ContainSingle(envelope => envelope.Id == messageId);
        leased[0].LeaseExpiresAt.Should().Be(requestNow.AddMinutes(5));
    }

    /// <summary>
    ///     Creates a store whose context factory always returns the same shared context so tests can assert
    ///     on stored rows through that context.
    /// </summary>
    /// <param name="timeProvider">The clock passed to the store constructor.</param>
    /// <returns>The store and its shared context.</returns>
    private static (EfCoreOutboxStore Store, TimeProviderOutboxDbContext Context) CreateStore(TimeProvider timeProvider)
    {
        var options = new DbContextOptionsBuilder<TimeProviderOutboxDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        var context = new TimeProviderOutboxDbContext(options);
        context.Database.EnsureCreated();
        var store = new EfCoreOutboxStore(
            _ => Task.FromResult<IOutboxDbContext>(context),
            new EntityFrameworkCoreOutboxStoreOptions(),
            timeProvider);
        return (store, context);
    }

    /// <summary>
    ///     Creates a pending envelope for lease tests.
    /// </summary>
    /// <param name="id">The message identifier.</param>
    /// <param name="visibleAfter">The visibility instant, or <see langword="null" /> for immediate visibility.</param>
    /// <returns>The pending envelope.</returns>
    private static OutboxEnvelope CreateEnvelope(Guid id, DateTimeOffset? visibleAfter)
    {
        return new OutboxEnvelope
        {
            Id = id,
            ContractName = "tests.events.clock",
            ContractVersion = 1,
            Payload = "{}",
            CreatedAt = ClockNow.AddHours(-1),
            VisibleAfter = visibleAfter,
            Status = OutboxStatus.Pending,
            AttemptCount = 0
        };
    }

    /// <summary>
    ///     Test database context that exposes outbox messages.
    /// </summary>
    private sealed class TimeProviderOutboxDbContext : DbContext, IOutboxDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="TimeProviderOutboxDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public TimeProviderOutboxDbContext(DbContextOptions<TimeProviderOutboxDbContext> options)
            : base(options)
        {
        }

        /// <inheritdoc />
        public DbSet<OutboxMessageEntity> OutboxMessages => Set<OutboxMessageEntity>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration();
        }
    }
}
