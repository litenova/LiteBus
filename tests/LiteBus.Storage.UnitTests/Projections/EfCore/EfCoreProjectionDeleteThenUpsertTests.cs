using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies a write list that deletes a key and writes the same key again ends with the written row stored.
/// </summary>
public sealed class EfCoreProjectionDeleteThenUpsertTests
{
    /// <summary>
    ///     Confirms a delete followed by an upsert for the same key in one write list stores the upserted row.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenDeleteThenUpsert_ShouldStoreUpsertedRow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);
            await SeedAsync(runner, "customer-1", "Ada").ConfigureAwait(false);

            IReadOnlyList<ProjectionWrite<Row, string>> writes =
            [
                new ProjectionWrite<Row, string>.Delete("customer-1"),
                new ProjectionWrite<Row, string>.Upsert("customer-1", new Row { CustomerId = "customer-1", Name = "Grace" }),
            ];

            await runner.RunStatelessAsync<Row, string, ChangedEvent>("customers", "event-1", writes).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.Rows.FindAsync("customer-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Name.Should().Be("Grace");
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a delete followed by an insert-if-absent for the same key in one write list stores the inserted row.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenDeleteThenInsertIfAbsent_ShouldStoreInsertedRow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);
            await SeedAsync(runner, "customer-1", "Ada").ConfigureAwait(false);

            IReadOnlyList<ProjectionWrite<Row, string>> writes =
            [
                new ProjectionWrite<Row, string>.Delete("customer-1"),
                new ProjectionWrite<Row, string>.InsertIfAbsent("customer-1", new Row { CustomerId = "customer-1", Name = "Grace" }),
            ];

            await runner.RunStatelessAsync<Row, string, ChangedEvent>("customers", "event-1", writes).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.Rows.FindAsync("customer-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Name.Should().Be("Grace");
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a delete followed by a version-guarded upsert stores the guarded row without a version comparison.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenDeleteThenUpsertIfNewer_ShouldStoreGuardedRow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);
            await SeedAsync(runner, "customer-1", "Ada").ConfigureAwait(false);

            IReadOnlyList<ProjectionWrite<Row, string>> writes =
            [
                new ProjectionWrite<Row, string>.Delete("customer-1"),
                new ProjectionWrite<Row, string>.UpsertIfNewer("customer-1", new Row { CustomerId = "customer-1", Name = "Grace" }, 1),
            ];

            await runner.RunStatelessAsync<Row, string, ChangedEvent>("customers", "event-1", writes).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.Rows.FindAsync("customer-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Name.Should().Be("Grace");
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a stateful event that deletes a key and then re-adds it in the same event stores the re-added row.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenKeyIsDeletedAndReadded_ShouldStoreReaddedRow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);
            await SeedAsync(runner, "customer-1", "Ada").ConfigureAwait(false);

            await runner.RunStatefulAsync<Row, string, ChangedEvent>(
                "customers",
                "event-1",
                new DeleteThenReaddProjection(),
                new ChangedEvent("customer-1", "Grace")).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.Rows.FindAsync("customer-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Name.Should().Be("Grace");
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static async Task SeedAsync(EfCoreProjectionTransactionRunner<TestDbContext> runner, string key, string name)
    {
        IReadOnlyList<ProjectionWrite<Row, string>> seed =
        [
            new ProjectionWrite<Row, string>.Upsert(key, new Row { CustomerId = key, Name = name }),
        ];

        await runner.RunStatelessAsync<Row, string, ChangedEvent>("customers", "event-seed", seed).ConfigureAwait(false);
    }

    private static string CreateDatabasePath()
    {
        return Path.Combine(Path.GetTempPath(), $"litebus-projection-delete-upsert-{Guid.NewGuid():N}.db");
    }

    private static DbContextOptions CreateOptions(string path)
    {
        return new DbContextOptionsBuilder().UseSqlite($"Data Source={path}").Options;
    }

    private static TestDbContext CreateDbContext(string path)
    {
        return new TestDbContext(CreateOptions(path));
    }

    private static EfCoreProjectionTransactionRunner<TestDbContext> CreateRunner(string path)
    {
        return new EfCoreProjectionTransactionRunner<TestDbContext>(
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

    private sealed class Row
    {
        public string CustomerId { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;
    }

    private sealed record ChangedEvent(string CustomerId, string Name) : IEvent;

    private sealed class DeleteThenReaddProjection : IStatefulProjection<Row, string, ChangedEvent>
    {
        private int calls;

        public IReadOnlyList<string> KeysFor(ChangedEvent message)
        {
            return [message.CustomerId, message.CustomerId];
        }

        public Row? Apply(string key, Row? current, ChangedEvent message)
        {
            calls++;
            return calls == 1
                ? null
                : new Row { CustomerId = key, Name = message.Name };
        }
    }

    private sealed class TestDbContext : DbContext, IProjectionDbContext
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
}
