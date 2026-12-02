using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using LiteBus.Runtime.Abstractions.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies the Entity Framework Core projection runner leases a fresh scoped context for every retry attempt.
/// </summary>
public sealed class EfCoreProjectionScopeFactoryTests
{
    /// <summary>
    ///     Confirms a conflicted first attempt retries on a second context and then commits.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenSaveConflictsOnce_ShouldRetryWithNewContext()
    {
        var path = CreateDatabasePath();
        try
        {
            var services = CreateServices(path, faultArmed: true);
            using var provider = services.BuildServiceProvider();
            await EnsureSchemaAsync(provider).ConfigureAwait(false);
            var runner = CreateRunner(provider);
            var counter = provider.GetRequiredService<ContextCreationCounter>();
            counter.Created = 0;

            await runner.RunStatefulAsync<ScopedOrderTotal, string, ScopedOrderPlacedEvent>(
                "scoped-totals",
                "event-1",
                new ScopedOrderTotalProjection(),
                new ScopedOrderPlacedEvent("order-1", 10)).ConfigureAwait(false);

            counter.Created.Should().Be(2);
            using var scope = provider.CreateScope();
            var verifier = scope.ServiceProvider.GetRequiredService<ScopedProjectionDbContext>();
            var row = await verifier.ScopedTotals.FindAsync("order-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Total.Should().Be(10);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a successful first attempt creates only one context.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenAttemptSucceeds_ShouldCreateOneContext()
    {
        var path = CreateDatabasePath();
        try
        {
            var services = CreateServices(path, faultArmed: false);
            using var provider = services.BuildServiceProvider();
            await EnsureSchemaAsync(provider).ConfigureAwait(false);
            var runner = CreateRunner(provider);
            var counter = provider.GetRequiredService<ContextCreationCounter>();
            counter.Created = 0;

            await runner.RunStatefulAsync<ScopedOrderTotal, string, ScopedOrderPlacedEvent>(
                "scoped-totals",
                "event-1",
                new ScopedOrderTotalProjection(),
                new ScopedOrderPlacedEvent("order-1", 10)).ConfigureAwait(false);

            counter.Created.Should().Be(1);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms an attempt without a registered context names the missing context.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenContextIsUnresolvable_ShouldThrow()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        var runner = new EfCoreProjectionTransactionRunner<ScopedProjectionDbContext>(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new EntityFrameworkCoreProjectionStoreOptions());

        var act = () => runner.RunStatefulAsync<ScopedOrderTotal, string, ScopedOrderPlacedEvent>(
            "scoped-totals",
            "event-1",
            new ScopedOrderTotalProjection(),
            new ScopedOrderPlacedEvent("order-1", 10));

        await act.Should().ThrowAsync<LiteBusDependencyResolutionException>().ConfigureAwait(false);
    }

    private static string CreateDatabasePath()
    {
        return Path.Combine(Path.GetTempPath(), $"litebus-projection-efcore-{Guid.NewGuid():N}.db");
    }

    private static DbContextOptions CreateOptions(string path)
    {
        return new DbContextOptionsBuilder().UseSqlite($"Data Source={path}").Options;
    }

    private static ServiceCollection CreateServices(string path, bool faultArmed)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new ContextCreationCounter());
        services.AddSingleton(new SaveFault { Armed = faultArmed });
        services.AddScoped<ScopedProjectionDbContext>(provider => new ScopedProjectionDbContext(
            CreateOptions(path),
            provider.GetRequiredService<ContextCreationCounter>(),
            provider.GetRequiredService<SaveFault>()));
        return services;
    }

    private static EfCoreProjectionTransactionRunner<ScopedProjectionDbContext> CreateRunner(IServiceProvider provider)
    {
        return new EfCoreProjectionTransactionRunner<ScopedProjectionDbContext>(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new EntityFrameworkCoreProjectionStoreOptions());
    }

    private static async Task EnsureSchemaAsync(IServiceProvider provider)
    {
        using var scope = provider.GetRequiredService<IServiceScopeFactory>().CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ScopedProjectionDbContext>();
        await dbContext.Database.EnsureCreatedAsync().ConfigureAwait(false);
    }

    private static void DeleteDatabaseFiles(string path)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        string[] candidates = [path, path + "-wal", path + "-shm", path + "-journal"];
        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                File.Delete(candidate);
            }
        }
    }

    private sealed class ContextCreationCounter
    {
        public int Created { get; set; }
    }

    private sealed class SaveFault
    {
        public bool Armed { get; set; }

        public bool Consume()
        {
            if (Armed)
            {
                Armed = false;
                return true;
            }

            return false;
        }
    }

    private sealed class ScopedOrderTotal
    {
        public string OrderId { get; set; } = string.Empty;

        public long Total { get; set; }
    }

    private sealed record ScopedOrderPlacedEvent(string OrderId, long Total) : IEvent;

    private sealed class ScopedOrderTotalProjection : IStatefulProjection<ScopedOrderTotal, string, ScopedOrderPlacedEvent>
    {
        public IReadOnlyList<string> KeysFor(ScopedOrderPlacedEvent message)
        {
            return [message.OrderId];
        }

        public ScopedOrderTotal? Apply(string key, ScopedOrderTotal? current, ScopedOrderPlacedEvent message)
        {
            return new ScopedOrderTotal
            {
                OrderId = key,
                Total = (current?.Total ?? 0) + message.Total,
            };
        }
    }

    private sealed class ScopedProjectionDbContext : DbContext, IProjectionDbContext
    {
        private readonly ContextCreationCounter _counter;
        private readonly SaveFault _fault;

        public ScopedProjectionDbContext(DbContextOptions options, ContextCreationCounter counter, SaveFault fault)
            : base(options)
        {
            _counter = counter;
            _fault = fault;
            _counter.Created++;
        }

        public DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents => Set<ProjectionProcessedEventEntity>();

        public DbSet<ScopedOrderTotal> ScopedTotals => Set<ScopedOrderTotal>();

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (_fault.Consume())
            {
                throw new DbUpdateConcurrencyException("Simulated optimistic concurrency conflict.");
            }

            return base.SaveChangesAsync(cancellationToken);
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.AddLiteBusProjectionModel();
            modelBuilder.Entity<ScopedOrderTotal>().HasKey(model => model.OrderId);
        }
    }
}
