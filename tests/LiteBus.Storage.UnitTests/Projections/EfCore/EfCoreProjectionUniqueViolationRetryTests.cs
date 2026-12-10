using LiteBus.Events.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies the Entity Framework Core projection runner retries a unique-violation save with a fresh context.
/// </summary>
public sealed class EfCoreProjectionUniqueViolationRetryTests
{
    /// <summary>
    ///     Confirms a stateless projection whose first save loses the concurrent first-write race retries and commits.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenSaveThrowsUniqueViolationOnce_ShouldRetryAndCommit()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var injector = new UniqueViolationInjector(failuresRemaining: 1);
            var runner = CreateRunner(path, injector);

            IReadOnlyList<ProjectionWrite<Row, string>> writes =
            [
                new ProjectionWrite<Row, string>.Upsert("customer-1", new Row { CustomerId = "customer-1", Name = "Ada" }),
            ];

            await runner.RunStatelessAsync<Row, string, ChangedEvent>("customers", "event-1", writes).ConfigureAwait(false);

            injector.Attempts.Should().Be(2);
            using var verifier = CreateDbContext(path);
            var row = await verifier.Rows.FindAsync("customer-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Name.Should().Be("Ada");
            (await verifier.ProjectionProcessedEvents.CountAsync().ConfigureAwait(false)).Should().Be(1);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a stateful projection whose first save loses the concurrent first-write race retries and commits.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenSaveThrowsUniqueViolationOnce_ShouldRetryAndCommit()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var injector = new UniqueViolationInjector(failuresRemaining: 1);
            var runner = CreateRunner(path, injector);

            await runner.RunStatefulAsync<Row, string, ChangedEvent>(
                "customers",
                "event-1",
                new CountingProjection(),
                new ChangedEvent("customer-1", "Ada")).ConfigureAwait(false);

            injector.Attempts.Should().Be(2);
            using var verifier = CreateDbContext(path);
            var row = await verifier.Rows.FindAsync("customer-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Name.Should().Be("Ada");
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a unique violation that outlasts the retry budget fails as a projection concurrency failure.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenUniqueViolationPersists_ShouldThrowAfterRetries()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var injector = new UniqueViolationInjector(failuresRemaining: int.MaxValue);
            var runner = new EfCoreProjectionTransactionRunner<FaultingDbContext>(
                _ => Task.FromResult(new FaultingDbContext(CreateOptions(path), injector)),
                new EntityFrameworkCoreProjectionStoreOptions(),
                new ProjectionOptions { MaxConcurrencyRetries = 1 });

            IReadOnlyList<ProjectionWrite<Row, string>> writes =
            [
                new ProjectionWrite<Row, string>.Upsert("customer-1", new Row { CustomerId = "customer-1", Name = "Ada" }),
            ];

            var act = () => runner.RunStatelessAsync<Row, string, ChangedEvent>("customers", "event-1", writes);

            await act.Should().ThrowAsync<ProjectionConcurrencyException>().ConfigureAwait(false);
            injector.Attempts.Should().Be(2);

            using var verifier = CreateDbContext(path);
            (await verifier.Rows.AnyAsync().ConfigureAwait(false)).Should().BeFalse();
            (await verifier.ProjectionProcessedEvents.AnyAsync().ConfigureAwait(false)).Should().BeFalse();
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static string CreateDatabasePath()
    {
        return Path.Combine(Path.GetTempPath(), $"litebus-projection-unique-retry-{Guid.NewGuid():N}.db");
    }

    private static DbContextOptions CreateOptions(string path)
    {
        return new DbContextOptionsBuilder().UseSqlite($"Data Source={path}").Options;
    }

    private static TestDbContext CreateDbContext(string path)
    {
        return new TestDbContext(CreateOptions(path));
    }

    private static EfCoreProjectionTransactionRunner<FaultingDbContext> CreateRunner(string path, UniqueViolationInjector injector)
    {
        return new EfCoreProjectionTransactionRunner<FaultingDbContext>(
            _ => Task.FromResult(new FaultingDbContext(CreateOptions(path), injector)),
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

    private sealed class UniqueViolationInjector
    {
        private int failuresRemaining;

        public UniqueViolationInjector(int failuresRemaining)
        {
            this.failuresRemaining = failuresRemaining;
        }

        public int Attempts { get; private set; }

        public bool Consume()
        {
            Attempts++;

            if (failuresRemaining > 0)
            {
                failuresRemaining--;
                return true;
            }

            return false;
        }
    }

    private sealed class Row
    {
        public string CustomerId { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;
    }

    private sealed record ChangedEvent(string CustomerId, string Name) : IEvent;

    private sealed class CountingProjection : IStatefulProjection<Row, string, ChangedEvent>
    {
        public IReadOnlyList<string> KeysFor(ChangedEvent message)
        {
            return [message.CustomerId];
        }

        public Row? Apply(string key, Row? current, ChangedEvent message)
        {
            return new Row { CustomerId = key, Name = message.Name };
        }
    }

    private class TestDbContext : DbContext, IProjectionDbContext
    {
        public TestDbContext(DbContextOptions options)
            : base(options)
        {
        }

        public DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents => Set<ProjectionProcessedEventEntity>();

        public DbSet<Row> Rows => Set<Row>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.AddLiteBusProjectionModel();
            modelBuilder.Entity<Row>().HasKey(model => model.CustomerId);
        }
    }

    private sealed class FaultingDbContext : TestDbContext
    {
        private readonly UniqueViolationInjector injector;

        public FaultingDbContext(DbContextOptions options, UniqueViolationInjector injector)
            : base(options)
        {
            this.injector = injector;
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (injector.Consume())
            {
                throw new DbUpdateException("UNIQUE constraint failed: Rows.CustomerId");
            }

            return base.SaveChangesAsync(cancellationToken);
        }
    }
}
