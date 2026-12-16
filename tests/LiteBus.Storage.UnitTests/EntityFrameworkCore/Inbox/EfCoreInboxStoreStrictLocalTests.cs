using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Storage.EntityFrameworkCore;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Inbox;

/// <summary>
///     Verifies single-add strict idempotency against rows staged on the same context.
/// </summary>
public sealed class EfCoreInboxStoreStrictLocalTests
{
    /// <summary>
    ///     Confirms a strict accept that differs from a staged row throws instead of reporting already accepted.
    /// </summary>
    [Fact]
    public async Task AddAsync_WithStrictStagedDuplicateChangedPayload_ShouldThrowConflict()
    {
        var options = new DbContextOptionsBuilder<StrictLocalInboxDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;

        var context = new StrictLocalInboxDbContext(options);
        await using (context.ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);

            var store = new EfCoreInboxStore(
                _ => Task.FromResult<IInboxDbContext>(context),
                new EntityFrameworkCoreInboxStoreOptions());
            var bound = store.UseExistingDbContext(context);

            var messageId = Guid.NewGuid();
            var now = new DateTimeOffset(2026, 6, 4, 10, 0, 0, TimeSpan.Zero);

            await bound.AddAsync(new InboxEnvelope
            {
                Id = messageId,
                ContractName = "orders.place",
                ContractVersion = 1,
                Payload = """{"orderId":"1"}""",
                CreatedAt = now,
                Status = InboxStatus.Pending,
                AttemptCount = 0,
                IdempotencyConflictMode = IdempotencyConflictMode.Strict
            }).ConfigureAwait(false);

            var action = () => bound.AddAsync(new InboxEnvelope
            {
                Id = messageId,
                ContractName = "orders.place",
                ContractVersion = 1,
                Payload = """{"orderId":"2"}""",
                CreatedAt = now,
                Status = InboxStatus.Pending,
                AttemptCount = 0,
                IdempotencyConflictMode = IdempotencyConflictMode.Strict
            });

            await action.Should().ThrowAsync<IdempotencyConflictException>().ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Confirms a failed insert is detached on a shared context so a retry accepts and persists the envelope.
    /// </summary>
    [Fact]
    public async Task AddAsync_WhenSaveFails_ShouldDetachFailedInsertSoRetrySucceeds()
    {
        var options = new DbContextOptionsBuilder<FailingSaveInboxDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;

        var context = new FailingSaveInboxDbContext(options);
        await using (context.ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);

            var store = new EfCoreInboxStore(
                _ => Task.FromResult<IInboxDbContext>(context),
                new EntityFrameworkCoreInboxStoreOptions());

            var envelope = new InboxEnvelope
            {
                Id = Guid.NewGuid(),
                ContractName = "orders.place",
                ContractVersion = 1,
                Payload = """{"orderId":"1"}""",
                CreatedAt = new DateTimeOffset(2026, 6, 4, 10, 0, 0, TimeSpan.Zero),
                Status = InboxStatus.Pending,
                AttemptCount = 0
            };

            context.FailNextSave = true;

            var action = () => store.AddAsync(envelope);
            await action.Should().ThrowAsync<DbUpdateException>().ConfigureAwait(false);

            context.InboxMessages.Local.Should().BeEmpty();

            var result = await store.AddAsync(envelope).ConfigureAwait(false);

            result.Outcome.Should().Be(InboxAcceptOutcome.Accepted);
            (await context.InboxMessages.CountAsync().ConfigureAwait(false)).Should().Be(1);
        }
    }

    /// <summary>
    ///     Test context whose next save fails once with a database update exception.
    /// </summary>
    private sealed class FailingSaveInboxDbContext : DbContext, IInboxDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="FailingSaveInboxDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public FailingSaveInboxDbContext(DbContextOptions<FailingSaveInboxDbContext> options)
            : base(options)
        {
        }

        /// <summary>
        ///     Gets or sets a value indicating whether the next save throws once.
        /// </summary>
        public bool FailNextSave { get; set; }

        /// <inheritdoc />
        public DbSet<InboxMessageEntity> InboxMessages => Set<InboxMessageEntity>();

        /// <inheritdoc />
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken)
        {
            if (FailNextSave)
            {
                FailNextSave = false;
                throw new DbUpdateException("Simulated insert failure.");
            }

            return base.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration();
        }
    }

    private sealed class StrictLocalInboxDbContext : DbContext, IInboxDbContext
    {
        public StrictLocalInboxDbContext(DbContextOptions<StrictLocalInboxDbContext> options)
            : base(options)
        {
        }

        public DbSet<InboxMessageEntity> InboxMessages => Set<InboxMessageEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration();
        }
    }
}
