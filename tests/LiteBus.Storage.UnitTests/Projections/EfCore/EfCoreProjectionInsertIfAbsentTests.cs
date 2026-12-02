using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies the Entity Framework Core projection runner inserts insert-if-absent writes only when the key is free.
/// </summary>
public sealed class EfCoreProjectionInsertIfAbsentTests
{
    /// <summary>
    ///     Confirms an insert-if-absent write stores the row when the key is free.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenKeyIsFree_ShouldInsertRow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            IReadOnlyList<ProjectionWrite<CustomerImportRow, string>> writes =
            [
                new ProjectionWrite<CustomerImportRow, string>.InsertIfAbsent("customer-9", new CustomerImportRow { CustomerId = "customer-9", Name = "Ada" }),
            ];

            await runner.RunStatelessAsync<CustomerImportRow, string, CustomerImportedEvent>("customer-imports", "event-1", writes).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.CustomerImports.FindAsync("customer-9").ConfigureAwait(false);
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
    ///     Confirms an insert-if-absent write keeps the existing row when the key is taken.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenKeyIsTaken_ShouldKeepExistingRow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            IReadOnlyList<ProjectionWrite<CustomerImportRow, string>> seed =
            [
                new ProjectionWrite<CustomerImportRow, string>.Upsert("customer-1", new CustomerImportRow { CustomerId = "customer-1", Name = "Ada" }),
            ];

            await runner.RunStatelessAsync<CustomerImportRow, string, CustomerImportedEvent>("customer-imports", "event-seed", seed).ConfigureAwait(false);

            IReadOnlyList<ProjectionWrite<CustomerImportRow, string>> redelivered =
            [
                new ProjectionWrite<CustomerImportRow, string>.InsertIfAbsent("customer-1", new CustomerImportRow { CustomerId = "customer-1", Name = "Mallory" }),
            ];

            await runner.RunStatelessAsync<CustomerImportRow, string, CustomerImportedEvent>("customer-imports", "event-redelivered", redelivered).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.CustomerImports.FindAsync("customer-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Name.Should().Be("Ada");
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms later writes in one batch win over an earlier insert-if-absent write for the same key.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenBatchStagesInsertThenUpsert_ShouldKeepLastWrite()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            IReadOnlyList<ProjectionWrite<CustomerImportRow, string>> writes =
            [
                new ProjectionWrite<CustomerImportRow, string>.InsertIfAbsent("customer-1", new CustomerImportRow { CustomerId = "customer-1", Name = "First" }),
                new ProjectionWrite<CustomerImportRow, string>.Upsert("customer-1", new CustomerImportRow { CustomerId = "customer-1", Name = "Second" }),
            ];

            await runner.RunStatelessAsync<CustomerImportRow, string, CustomerImportedEvent>("customer-imports", "event-1", writes).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.CustomerImports.FindAsync("customer-1").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Name.Should().Be("Second");
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms an insert-if-absent write with no value fails before touching the database.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenValueIsNull_ShouldThrow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            IReadOnlyList<ProjectionWrite<CustomerImportRow, string>> writes =
            [
                new ProjectionWrite<CustomerImportRow, string>.InsertIfAbsent("customer-1", null!),
            ];

            var act = () => runner.RunStatelessAsync<CustomerImportRow, string, CustomerImportedEvent>("customer-imports", "event-1", writes);

            await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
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

    private static CustomerImportDbContext CreateDbContext(string path)
    {
        return new CustomerImportDbContext(CreateOptions(path));
    }

    private static EfCoreProjectionTransactionRunner<CustomerImportDbContext> CreateRunner(string path)
    {
        return new EfCoreProjectionTransactionRunner<CustomerImportDbContext>(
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

    private sealed class CustomerImportRow
    {
        public string CustomerId { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;
    }

    private sealed record CustomerImportedEvent(string CustomerId, string Name) : IEvent;

    private sealed class CustomerImportDbContext : DbContext, IProjectionDbContext
    {
        public CustomerImportDbContext(DbContextOptions options)
            : base(options)
        {
        }

        public DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents => Set<ProjectionProcessedEventEntity>();

        public DbSet<CustomerImportRow> CustomerImports => Set<CustomerImportRow>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.AddLiteBusProjectionModel();
            modelBuilder.Entity<CustomerImportRow>().HasKey(model => model.CustomerId);
        }
    }
}
