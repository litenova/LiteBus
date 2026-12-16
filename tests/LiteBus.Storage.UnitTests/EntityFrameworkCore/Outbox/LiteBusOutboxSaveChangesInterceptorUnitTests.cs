using System.Collections.Concurrent;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Outbox.Abstractions;
using Microsoft.EntityFrameworkCore;
using LiteBus.Outbox.Storage.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Outbox;

/// <summary>
///     Unit tests for <see cref="LiteBusOutboxSaveChangesInterceptor" /> pending queue behavior.
/// </summary>
public sealed class LiteBusOutboxSaveChangesInterceptorUnitTests
{
    /// <summary>
    ///     Confirms pending envelopes stay queued when the flush fails before any envelope is added, so a retry
    ///     on the same context throws again instead of silently succeeding without the envelope.
    /// </summary>
    [Fact]
    public async Task SavingChanges_when_context_is_not_outbox_db_context_should_keep_pending_and_throw_on_retry()
    {
        var interceptor = new LiteBusOutboxSaveChangesInterceptor();
        var envelope = CreateFullEnvelope();

        var options = new DbContextOptionsBuilder<NonOutboxDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .AddLiteBusOutboxInterceptor(interceptor)
            .Options;

        var context = new NonOutboxDbContext(options);
        await using (context.ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
            interceptor.Enqueue(context, envelope);

            var act = () => context.SaveChangesAsync();
            await act.Should().ThrowAsync<InvalidOperationException>();

            // The pending entry is keyed by this context and survives the failed flush: a retry fails loudly
            // again instead of losing the envelope and reporting a successful save.
            await act.Should().ThrowAsync<InvalidOperationException>();

            var replayedEnvelope = envelope with { Id = Guid.NewGuid(), Payload = """{"replayed":false}""" };

            var outboxOptions = new DbContextOptionsBuilder<InterceptorOutboxDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .AddLiteBusOutboxInterceptor(interceptor)
                .Options;

            var outboxContext = new InterceptorOutboxDbContext(outboxOptions);
            await using (outboxContext.ConfigureAwait(false))
            {
                await outboxContext.Database.EnsureCreatedAsync().ConfigureAwait(false);
                interceptor.Enqueue(outboxContext, replayedEnvelope);

                await outboxContext.SaveChangesAsync().ConfigureAwait(false);

                var stored = await outboxContext.OutboxMessages.SingleAsync().ConfigureAwait(false);
                stored.Id.Should().Be(replayedEnvelope.Id);
                stored.Payload.Should().Contain("replayed");
                stored.IdempotencyKey.Should().Be(envelope.IdempotencyKey);
                stored.TraceContext.Should().Be(envelope.TraceContext);
            }
        }
    }

    /// <summary>
    ///     Confirms parallel saves on different contexts sharing one interceptor isolate pending envelopes per context.
    /// </summary>
    [Fact]
    public async Task SavingChangesAsync_when_multiple_contexts_save_concurrently_should_persist_isolated_envelopes()
    {
        const int contextCount = 8;
        var interceptor = new LiteBusOutboxSaveChangesInterceptor();

        var envelopes = Enumerable.Range(0, contextCount)
            .Select(index => CreateFullEnvelope() with
            {
                Id = Guid.NewGuid(),
                IdempotencyKey = $"parallel-{index}",
                Payload = $$"""{"index":{{index}}}"""
            })
            .ToArray();

        var storedIds = new ConcurrentBag<Guid>();

        await Task.WhenAll(Enumerable.Range(0, contextCount).Select(async index =>
        {
            var options = new DbContextOptionsBuilder<InterceptorOutboxDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .AddLiteBusOutboxInterceptor(interceptor)
                .Options;

            var context = new InterceptorOutboxDbContext(options);
            await using (context.ConfigureAwait(false))
            {
                await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
                interceptor.Enqueue(context, envelopes[index]);
                await context.SaveChangesAsync().ConfigureAwait(false);
                storedIds.Add((await context.OutboxMessages.SingleAsync().ConfigureAwait(false)).Id);
            }
        }));

        storedIds.Should().BeEquivalentTo(envelopes.Select(envelope => envelope.Id));
    }

    /// <summary>
    ///     Confirms parallel enqueues on one context accumulate in the interceptor pending list for a single save.
    /// </summary>
    [Fact]
    public async Task SavingChangesAsync_when_same_context_accumulates_parallel_enqueues_should_persist_all_envelopes()
    {
        const int envelopeCount = 8;
        var interceptor = new LiteBusOutboxSaveChangesInterceptor();

        var envelopes = Enumerable.Range(0, envelopeCount)
            .Select(index => CreateFullEnvelope() with
            {
                Id = Guid.NewGuid(),
                IdempotencyKey = $"same-context-{index}",
                Payload = $$"""{"index":{{index}}}"""
            })
            .ToArray();

        var options = new DbContextOptionsBuilder<InterceptorOutboxDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .AddLiteBusOutboxInterceptor(interceptor)
            .Options;

        var context = new InterceptorOutboxDbContext(options);
        await using (context.ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);

            var enqueueLock = new object();

            await Task.WhenAll(envelopes.Select(envelope => Task.Run(() =>
            {
                lock (enqueueLock)
                {
                    interceptor.Enqueue(context, envelope);
                }
            }))).ConfigureAwait(false);


            await context.SaveChangesAsync().ConfigureAwait(false);

            var stored = await context.OutboxMessages.AsNoTracking().ToListAsync().ConfigureAwait(false);
            stored.Should().HaveCount(envelopeCount);
            stored.Select(message => message.Id).Should().OnlyHaveUniqueItems();
        }
    }

    /// <summary>
    ///     Confirms a strict duplicate partway through the flush detaches the rows already added by that flush
    ///     and keeps the pending batch queued, so nothing is stored and a retry fails the same way instead of
    ///     persisting only the envelopes added before the throw.
    /// </summary>
    [Fact]
    public async Task SavingChanges_when_strict_duplicate_throws_mid_flush_should_detach_added_rows_and_keep_pending()
    {
        var interceptor = new LiteBusOutboxSaveChangesInterceptor();
        var sharedId = Guid.NewGuid();

        var options = new DbContextOptionsBuilder<InterceptorOutboxDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .AddLiteBusOutboxInterceptor(interceptor)
            .Options;

        var context = new InterceptorOutboxDbContext(options);
        await using (context.ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);

            interceptor.Enqueue(context, CreateFullEnvelope() with
            {
                Id = sharedId,
                IdempotencyConflictMode = IdempotencyConflictMode.Strict
            });
            interceptor.Enqueue(context, CreateFullEnvelope() with
            {
                Id = sharedId,
                Payload = """{"duplicate":true}""",
                IdempotencyConflictMode = IdempotencyConflictMode.Strict
            });

            var act = () => context.SaveChangesAsync();
            await act.Should().ThrowAsync<InvalidOperationException>();

            context.OutboxMessages.Local.Should().BeEmpty();
            (await context.OutboxMessages.AsNoTracking().CountAsync().ConfigureAwait(false)).Should().Be(0);

            await act.Should().ThrowAsync<InvalidOperationException>();
        }
    }

    private static OutboxEnvelope CreateFullEnvelope()
    {
        return new OutboxEnvelope
        {
            Id = Guid.NewGuid(),
            ContractName = "orders.events.submitted",
            ContractVersion = 3,
            Payload = """{"orderId":"1"}""",
            Topic = "orders",
            CreatedAt = new DateTimeOffset(2026, 6, 4, 10, 0, 0, TimeSpan.Zero),
            VisibleAfter = new DateTimeOffset(2026, 6, 4, 10, 5, 0, TimeSpan.Zero),
            Status = OutboxStatus.Pending,
            AttemptCount = 0,
            LeaseOwner = null,
            LeaseExpiresAt = null,
            LastError = null,
            CorrelationId = "corr",
            CausationId = "cause",
            TenantId = "tenant",
            IdempotencyKey = "idem-full",
            TraceContext = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
        };
    }

    private sealed class NonOutboxDbContext : DbContext
    {
        public NonOutboxDbContext(DbContextOptions<NonOutboxDbContext> options)
            : base(options)
        {
        }
    }

    private sealed class InterceptorOutboxDbContext : DbContext, IOutboxDbContext
    {
        public InterceptorOutboxDbContext(DbContextOptions<InterceptorOutboxDbContext> options)
            : base(options)
        {
        }

        public DbSet<OutboxMessageEntity> OutboxMessages => Set<OutboxMessageEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration();
        }
    }
}
