using System.Collections.Concurrent;
using LiteBus.Inbox.Abstractions;
using Microsoft.EntityFrameworkCore;
using LiteBus.Inbox.Storage.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Inbox;

/// <summary>
///     Unit tests for <see cref="LiteBusInboxSaveChangesInterceptor" /> pending queue behavior.
/// </summary>
public sealed class LiteBusInboxSaveChangesInterceptorUnitTests
{
    /// <summary>
    ///     Confirms pending envelopes are cleared before the flush exception so a later save does not replay them.
    /// </summary>
    [Fact]
    public async Task SavingChanges_when_context_is_not_inbox_db_context_should_clear_pending_without_replay()
    {
        var interceptor = new LiteBusInboxSaveChangesInterceptor();
        var envelope = CreateFullEnvelope();

        var options = new DbContextOptionsBuilder<NonInboxDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .AddLiteBusInboxInterceptor(interceptor)
            .Options;

        var nonInboxContext = new NonInboxDbContext(options);
        await using (nonInboxContext.ConfigureAwait(false))
        {
            await nonInboxContext.Database.EnsureCreatedAsync().ConfigureAwait(false);

            interceptor.Enqueue(nonInboxContext, envelope);

            var act = () => nonInboxContext.SaveChangesAsync();
            await act.Should().ThrowAsync<InvalidOperationException>();

            var replayedEnvelope = envelope with { Id = Guid.NewGuid(), Payload = """{"replayed":false}""" };

            var inboxOptions = new DbContextOptionsBuilder<InterceptorInboxDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .AddLiteBusInboxInterceptor(interceptor)
                .Options;

            var inboxContext = new InterceptorInboxDbContext(inboxOptions);
            await using (inboxContext.ConfigureAwait(false))
            {
                await inboxContext.Database.EnsureCreatedAsync().ConfigureAwait(false);

                interceptor.Enqueue(inboxContext, replayedEnvelope);

                await inboxContext.SaveChangesAsync().ConfigureAwait(false);

                var stored = await inboxContext.InboxMessages.SingleAsync().ConfigureAwait(false);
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
        var interceptor = new LiteBusInboxSaveChangesInterceptor();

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
            var options = new DbContextOptionsBuilder<InterceptorInboxDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .AddLiteBusInboxInterceptor(interceptor)
                .Options;

            var context = new InterceptorInboxDbContext(options);
            await using (context.ConfigureAwait(false))
            {
                await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
                interceptor.Enqueue(context, envelopes[index]);
                await context.SaveChangesAsync().ConfigureAwait(false);
                storedIds.Add((await context.InboxMessages.SingleAsync().ConfigureAwait(false)).Id);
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
        var interceptor = new LiteBusInboxSaveChangesInterceptor();

        var envelopes = Enumerable.Range(0, envelopeCount)
            .Select(index => CreateFullEnvelope() with
            {
                Id = Guid.NewGuid(),
                IdempotencyKey = $"same-context-{index}",
                Payload = $$"""{"index":{{index}}}"""
            })
            .ToArray();

        var options = new DbContextOptionsBuilder<InterceptorInboxDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .AddLiteBusInboxInterceptor(interceptor)
            .Options;

        var context = new InterceptorInboxDbContext(options);
        await using (context.ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);

            await Task.WhenAll(envelopes.Select(envelope => Task.Run(() => interceptor.Enqueue(context, envelope)))).ConfigureAwait(false);

            await context.SaveChangesAsync().ConfigureAwait(false);

            var stored = await context.InboxMessages.AsNoTracking().ToListAsync().ConfigureAwait(false);
            stored.Should().HaveCount(envelopeCount);
            stored.Select(message => message.Id).Should().OnlyHaveUniqueItems();
        }
    }

    /// <summary>
    ///     Confirms a strict duplicate in one flush throws before any envelope of the flush is tracked.
    /// </summary>
    [Fact]
    public async Task SavingChangesAsync_with_strict_duplicate_ids_should_not_track_partial_flush()
    {
        var interceptor = new LiteBusInboxSaveChangesInterceptor();

        var options = new DbContextOptionsBuilder<InterceptorInboxDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .AddLiteBusInboxInterceptor(interceptor)
            .Options;

        var context = new InterceptorInboxDbContext(options);
        await using (context.ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);

            var messageId = Guid.NewGuid();
            var first = CreateFullEnvelope() with
            {
                Id = messageId,
                IdempotencyKey = "strict-first",
                IdempotencyConflictMode = LiteBus.Messaging.Abstractions.DurableMessaging.IdempotencyConflictMode.Strict
            };
            var duplicate = CreateFullEnvelope() with
            {
                Id = messageId,
                IdempotencyKey = "strict-duplicate",
                Payload = """{"orderId":"2"}""",
                IdempotencyConflictMode = LiteBus.Messaging.Abstractions.DurableMessaging.IdempotencyConflictMode.Strict
            };

            interceptor.Enqueue(context, first);
            interceptor.Enqueue(context, duplicate);

            var act = () => context.SaveChangesAsync();
            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

            context.InboxMessages.Local.Should().BeEmpty();

            var fresh = CreateFullEnvelope() with { Id = Guid.NewGuid(), IdempotencyKey = "strict-fresh" };
            interceptor.Enqueue(context, fresh);

            await context.SaveChangesAsync().ConfigureAwait(false);

            var stored = await context.InboxMessages.AsNoTracking().ToListAsync().ConfigureAwait(false);
            stored.Should().ContainSingle();
            stored[0].Id.Should().Be(fresh.Id);
        }
    }

    private static InboxEnvelope CreateFullEnvelope()
    {
        return new InboxEnvelope
        {
            Id = Guid.NewGuid(),
            ContractName = "orders.commands.submit",
            ContractVersion = 3,
            Payload = """{"orderId":"1"}""",
            CreatedAt = new DateTimeOffset(2026, 6, 4, 10, 0, 0, TimeSpan.Zero),
            VisibleAfter = new DateTimeOffset(2026, 6, 4, 10, 5, 0, TimeSpan.Zero),
            Status = InboxStatus.Pending,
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

    private sealed class NonInboxDbContext : DbContext
    {
        public NonInboxDbContext(DbContextOptions<NonInboxDbContext> options)
            : base(options)
        {
        }
    }

    private sealed class InterceptorInboxDbContext : DbContext, IInboxDbContext
    {
        public InterceptorInboxDbContext(DbContextOptions<InterceptorInboxDbContext> options)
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
