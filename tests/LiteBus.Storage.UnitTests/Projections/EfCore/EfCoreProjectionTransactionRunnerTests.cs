using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies the Entity Framework Core projection transaction runner applies projections transactionally on SQLite.
/// </summary>
public sealed class EfCoreProjectionTransactionRunnerTests
{
    /// <summary>
    ///     Confirms stateless upsert writes persist read-model rows with one deduplication marker.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenUpsertWritesAreProjected_ShouldPersistReadModelRows()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            IReadOnlyList<ProjectionWrite<CustomerNameReadModel, string>> writes =
            [
                new ProjectionWrite<CustomerNameReadModel, string>.Upsert("customer-1", new CustomerNameReadModel { CustomerId = "customer-1", Name = "Ada", SourceVersion = 1 }),
                new ProjectionWrite<CustomerNameReadModel, string>.Upsert("customer-2", new CustomerNameReadModel { CustomerId = "customer-2", Name = "Bob", SourceVersion = 1 }),
            ];

            await runner.RunStatelessAsync<CustomerNameReadModel, string, CustomerRenamedEvent>("customer-names", "event-1", writes).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var first = await verifier.CustomerNames.FindAsync("customer-1").ConfigureAwait(false);
            first.Should().NotBeNull();
            first!.Name.Should().Be("Ada");
            var second = await verifier.CustomerNames.FindAsync("customer-2").ConfigureAwait(false);
            second.Should().NotBeNull();
            second!.Name.Should().Be("Bob");
            (await verifier.ProjectionProcessedEvents.CountAsync().ConfigureAwait(false)).Should().Be(1);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms redelivering one event identifier leaves read-model rows unchanged.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenSameEventIdIsRedelivered_ShouldLeaveReadModelsUnchanged()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            IReadOnlyList<ProjectionWrite<CustomerNameReadModel, string>> first =
            [
                new ProjectionWrite<CustomerNameReadModel, string>.Upsert("customer-1", new CustomerNameReadModel { CustomerId = "customer-1", Name = "Ada", SourceVersion = 1 }),
            ];

            await runner.RunStatelessAsync<CustomerNameReadModel, string, CustomerRenamedEvent>("customer-names", "event-1", first).ConfigureAwait(false);

            IReadOnlyList<ProjectionWrite<CustomerNameReadModel, string>> redelivered =
            [
                new ProjectionWrite<CustomerNameReadModel, string>.Upsert("customer-1", new CustomerNameReadModel { CustomerId = "customer-1", Name = "Mallory", SourceVersion = 2 }),
            ];

            await runner.RunStatelessAsync<CustomerNameReadModel, string, CustomerRenamedEvent>("customer-names", "event-1", redelivered).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.CustomerNames.FindAsync("customer-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Name.Should().Be("Ada");
            row.SourceVersion.Should().Be(1);
            (await verifier.ProjectionProcessedEvents.CountAsync().ConfigureAwait(false)).Should().Be(1);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms an older guarded version retried after a newer one never regresses the stored row.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenOlderVersionArrivesAfterNewer_ShouldKeepNewerRow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            IReadOnlyList<ProjectionWrite<CustomerNameReadModel, string>> newer =
            [
                new ProjectionWrite<CustomerNameReadModel, string>.UpsertIfNewer("customer-1", new CustomerNameReadModel { CustomerId = "customer-1", Name = "New", SourceVersion = 5 }, 5),
            ];

            await runner.RunStatelessAsync<CustomerNameReadModel, string, CustomerRenamedEvent>("customer-names", "event-newer", newer).ConfigureAwait(false);

            IReadOnlyList<ProjectionWrite<CustomerNameReadModel, string>> older =
            [
                new ProjectionWrite<CustomerNameReadModel, string>.UpsertIfNewer("customer-1", new CustomerNameReadModel { CustomerId = "customer-1", Name = "Old", SourceVersion = 3 }, 3),
            ];

            await runner.RunStatelessAsync<CustomerNameReadModel, string, CustomerRenamedEvent>("customer-names", "event-older", older).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.CustomerNames.FindAsync("customer-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Name.Should().Be("New");
            row.SourceVersion.Should().Be(5);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms delete writes remove the keyed row and every row matching the filter expression.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenDeleteWritesAreProjected_ShouldRemoveMatchingRows()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            IReadOnlyList<ProjectionWrite<CustomerNameReadModel, string>> seed =
            [
                new ProjectionWrite<CustomerNameReadModel, string>.Upsert("customer-1", new CustomerNameReadModel { CustomerId = "customer-1", Name = "Ada", SourceVersion = 1 }),
                new ProjectionWrite<CustomerNameReadModel, string>.Upsert("customer-2", new CustomerNameReadModel { CustomerId = "customer-2", Name = "Bob", SourceVersion = 1 }),
                new ProjectionWrite<CustomerNameReadModel, string>.Upsert("customer-3", new CustomerNameReadModel { CustomerId = "customer-3", Name = "Carol", SourceVersion = 1 }),
            ];

            await runner.RunStatelessAsync<CustomerNameReadModel, string, CustomerRenamedEvent>("customer-names", "event-seed", seed).ConfigureAwait(false);

            IReadOnlyList<ProjectionWrite<CustomerNameReadModel, string>> deletes =
            [
                new ProjectionWrite<CustomerNameReadModel, string>.Delete("customer-2"),
                new ProjectionWrite<CustomerNameReadModel, string>.DeleteWhere(model => model.Name == "Carol"),
            ];

            await runner.RunStatelessAsync<CustomerNameReadModel, string, CustomerRenamedEvent>("customer-names", "event-delete", deletes).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var remaining = await verifier.CustomerNames.FindAsync("customer-1").ConfigureAwait(false);
            remaining.Should().NotBeNull();
            remaining!.Name.Should().Be("Ada");
            (await verifier.CustomerNames.FindAsync("customer-2").ConfigureAwait(false)).Should().BeNull();
            (await verifier.CustomerNames.FindAsync("customer-3").ConfigureAwait(false)).Should().BeNull();
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms stateful accumulation applies each event identifier exactly once.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenEventsAccumulate_ShouldCountEachDeliveryOnce()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);
            var projection = new OrderTotalProjection();

            await runner.RunStatefulAsync<OrderTotalReadModel, string, OrderPlacedEvent>("order-totals", "event-1", projection, new OrderPlacedEvent("order-1", 10, 1)).ConfigureAwait(false);
            await runner.RunStatefulAsync<OrderTotalReadModel, string, OrderPlacedEvent>("order-totals", "event-2", projection, new OrderPlacedEvent("order-1", 20, 2)).ConfigureAwait(false);
            await runner.RunStatefulAsync<OrderTotalReadModel, string, OrderPlacedEvent>("order-totals", "event-2", projection, new OrderPlacedEvent("order-1", 20, 2)).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.OrderTotals.FindAsync("order-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Total.Should().Be(30);
            row.SourceVersion.Should().Be(2);
            (await verifier.ProjectionProcessedEvents.CountAsync().ConfigureAwait(false)).Should().Be(2);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a stale stateful retry applied after a newer version keeps the newer row.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenStaleVersionArrivesAfterNewer_ShouldSkipRegression()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);
            var projection = new OrderTotalProjection();

            await runner.RunStatefulAsync<OrderTotalReadModel, string, OrderPlacedEvent>("order-totals", "event-newer", projection, new OrderPlacedEvent("order-1", 50, 5)).ConfigureAwait(false);
            await runner.RunStatefulAsync<OrderTotalReadModel, string, OrderPlacedEvent>("order-totals", "event-older", projection, new OrderPlacedEvent("order-1", 10, 3)).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.OrderTotals.FindAsync("order-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Total.Should().Be(50);
            row.SourceVersion.Should().Be(5);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms an optimistic concurrency conflict retries with reloaded state and then commits.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenSaveConflictsOnce_ShouldRetryAndCommit()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var injector = new ConflictInjector();
            var runner = new EfCoreProjectionTransactionRunner<ConflictingProjectionTestDbContext>(
                _ => Task.FromResult(new ConflictingProjectionTestDbContext(CreateOptions(path), injector)),
                new EntityFrameworkCoreProjectionStoreOptions());

            await runner.RunStatefulAsync<OrderTotalReadModel, string, OrderPlacedEvent>("order-totals", "event-1", new OrderTotalProjection(), new OrderPlacedEvent("order-1", 10, 1)).ConfigureAwait(false);

            injector.Consumed.Should().BeTrue();
            using var verifier = CreateDbContext(path);
            var row = await verifier.OrderTotals.FindAsync("order-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Total.Should().Be(10);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a failing projection leaves no partial rows and no deduplication marker behind.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenProjectionThrows_ShouldLeaveNoPartialWrites()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);
            var projection = new FlakyOrderTotalProjection();

            var act = () => runner.RunStatefulAsync<OrderTotalReadModel, string, OrderPlacedEvent>("order-totals", "event-1", projection, new OrderPlacedEvent("order-1", 10, 1));

            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

            using (var verifier = CreateDbContext(path))
            {
                (await verifier.OrderTotals.AnyAsync().ConfigureAwait(false)).Should().BeFalse();
                (await verifier.ProjectionProcessedEvents.AnyAsync().ConfigureAwait(false)).Should().BeFalse();
            }

            projection.FailNextApply = false;

            await runner.RunStatefulAsync<OrderTotalReadModel, string, OrderPlacedEvent>("order-totals", "event-1", projection, new OrderPlacedEvent("order-1", 10, 1)).ConfigureAwait(false);

            using (var verifier = CreateDbContext(path))
            {
                var row = await verifier.OrderTotals.FindAsync("order-1").ConfigureAwait(false);
                row.Should().NotBeNull();
                row!.Total.Should().Be(10);
            }
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static string CreateDatabasePath()
    {
        return Path.Combine(Path.GetTempPath(), $"litebus-projection-efcore-{Guid.NewGuid():N}.db");
    }

    private static DbContextOptions CreateOptions(string path)
    {
        return new DbContextOptionsBuilder().UseSqlite($"Data Source={path}").Options;
    }

    private static ProjectionTestDbContext CreateDbContext(string path)
    {
        return new ProjectionTestDbContext(CreateOptions(path));
    }

    private static EfCoreProjectionTransactionRunner<ProjectionTestDbContext> CreateRunner(string path)
    {
        return new EfCoreProjectionTransactionRunner<ProjectionTestDbContext>(
            _ => Task.FromResult(CreateDbContext(path)),
            new EntityFrameworkCoreProjectionStoreOptions());
    }

    private static async Task EnsureSchemaAsync(string path)
    {
        using var dbContext = CreateDbContext(path);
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

    private sealed class OrderTotalReadModel : IVersionedReadModel
    {
        public string OrderId { get; set; } = string.Empty;

        public long Total { get; set; }

        public long SourceVersion { get; set; }
    }

    private sealed class CustomerNameReadModel : IVersionedReadModel
    {
        public string CustomerId { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public long SourceVersion { get; set; }
    }

    private sealed record OrderPlacedEvent(string OrderId, long Total, long SourceVersion) : IEvent;

    private sealed record CustomerRenamedEvent(string CustomerId, string Name, long SourceVersion) : IEvent;

    private sealed class OrderTotalProjection : IStatefulProjection<OrderTotalReadModel, string, OrderPlacedEvent>
    {
        public IReadOnlyList<string> KeysFor(OrderPlacedEvent message)
        {
            return [message.OrderId];
        }

        public OrderTotalReadModel? Apply(string key, OrderTotalReadModel? current, OrderPlacedEvent message)
        {
            return new OrderTotalReadModel
            {
                OrderId = key,
                Total = (current?.Total ?? 0) + message.Total,
                SourceVersion = message.SourceVersion,
            };
        }
    }

    private sealed class FlakyOrderTotalProjection : IStatefulProjection<OrderTotalReadModel, string, OrderPlacedEvent>
    {
        public bool FailNextApply { get; set; } = true;

        public IReadOnlyList<string> KeysFor(OrderPlacedEvent message)
        {
            return [message.OrderId];
        }

        public OrderTotalReadModel? Apply(string key, OrderTotalReadModel? current, OrderPlacedEvent message)
        {
            if (FailNextApply)
            {
                throw new InvalidOperationException("Simulated projection failure.");
            }

            return new OrderTotalReadModel
            {
                OrderId = key,
                Total = (current?.Total ?? 0) + message.Total,
                SourceVersion = message.SourceVersion,
            };
        }
    }

    private sealed class ConflictInjector
    {
        private bool armed = true;

        public bool Consumed => !armed;

        public bool Consume()
        {
            if (armed)
            {
                armed = false;
                return true;
            }

            return false;
        }
    }

    private class ProjectionTestDbContext : DbContext, IProjectionDbContext
    {
        public ProjectionTestDbContext(DbContextOptions options)
            : base(options)
        {
        }

        public DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents => Set<ProjectionProcessedEventEntity>();

        public DbSet<OrderTotalReadModel> OrderTotals => Set<OrderTotalReadModel>();

        public DbSet<CustomerNameReadModel> CustomerNames => Set<CustomerNameReadModel>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.AddLiteBusProjectionModel();
            modelBuilder.Entity<OrderTotalReadModel>().HasKey(model => model.OrderId);
            modelBuilder.Entity<CustomerNameReadModel>().HasKey(model => model.CustomerId);
        }
    }

    private sealed class ConflictingProjectionTestDbContext : ProjectionTestDbContext
    {
        private readonly ConflictInjector _injector;

        public ConflictingProjectionTestDbContext(DbContextOptions options, ConflictInjector injector)
            : base(options)
        {
            _injector = injector;
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (_injector.Consume())
            {
                throw new DbUpdateConcurrencyException("Simulated optimistic concurrency conflict.");
            }

            return base.SaveChangesAsync(cancellationToken);
        }
    }
}
