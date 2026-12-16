using AwesomeAssertions;
using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Enterprise.UnitTests.Projections;

/// <summary>
///     Verifies the Entity Framework Core projection runner keeps the source-version guard aligned with the
///     other adapters for unconditional, insert-only, and guarded writes.
/// </summary>
public sealed class EfCoreProjectionSourceVersionTests
{
    /// <summary>
    ///     Confirms an unconditional upsert stamps its version, so an older guarded write is skipped.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenUpsertStampsVersion_ShouldSkipOlderGuardedWrite()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            await runner.RunStatelessAsync<VersionedRow, string, Changed>(
                "customers",
                "e1",
                [new ProjectionWrite<VersionedRow, string>.Upsert("c1", Row("New", 5))]).ConfigureAwait(false);
            await runner.RunStatelessAsync<VersionedRow, string, Changed>(
                "customers",
                "e2",
                [new ProjectionWrite<VersionedRow, string>.UpsertIfNewer("c1", Row("Old", 3), 3)]).ConfigureAwait(false);

            var row = await LoadAsync(path).ConfigureAwait(false);
            row!.Name.Should().Be("New");
            row.SourceVersion.Should().Be(5);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms an insert-if-absent write stamps its version, so an older guarded write is skipped.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenInsertIfAbsentStampsVersion_ShouldSkipOlderGuardedWrite()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            await runner.RunStatelessAsync<VersionedRow, string, Changed>(
                "customers",
                "e1",
                [new ProjectionWrite<VersionedRow, string>.InsertIfAbsent("c1", Row("New", 5))]).ConfigureAwait(false);
            await runner.RunStatelessAsync<VersionedRow, string, Changed>(
                "customers",
                "e2",
                [new ProjectionWrite<VersionedRow, string>.UpsertIfNewer("c1", Row("Old", 3), 3)]).ConfigureAwait(false);

            var row = await LoadAsync(path).ConfigureAwait(false);
            row!.Name.Should().Be("New");
            row.SourceVersion.Should().Be(5);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms an unconditional upsert carrying a stale version overwrites the row and resets the guard,
    ///     so a guarded write newer than the stale version is applied.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenStaleUpsertResetsGuard_ShouldApplyNewerGuardedWrite()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            await runner.RunStatelessAsync<VersionedRow, string, Changed>(
                "customers",
                "e1",
                [new ProjectionWrite<VersionedRow, string>.Upsert("c1", Row("New", 5))]).ConfigureAwait(false);
            await runner.RunStatelessAsync<VersionedRow, string, Changed>(
                "customers",
                "e2",
                [new ProjectionWrite<VersionedRow, string>.Upsert("c1", Row("Stale", 2))]).ConfigureAwait(false);
            await runner.RunStatelessAsync<VersionedRow, string, Changed>(
                "customers",
                "e3",
                [new ProjectionWrite<VersionedRow, string>.UpsertIfNewer("c1", Row("Guarded", 3), 3)]).ConfigureAwait(false);

            var row = await LoadAsync(path).ConfigureAwait(false);
            row!.Name.Should().Be("Guarded");
            row.SourceVersion.Should().Be(3);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a guarded write stamps its explicit version as the guard even when the value carries a
    ///     different one, so a later guarded write between the two versions is skipped.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenGuardedWriteStampsExplicitVersion_ShouldSkipIntermediateVersion()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            await runner.RunStatelessAsync<VersionedRow, string, Changed>(
                "customers",
                "e1",
                [new ProjectionWrite<VersionedRow, string>.UpsertIfNewer("c1", Row("Explicit", 3), 5)]).ConfigureAwait(false);
            await runner.RunStatelessAsync<VersionedRow, string, Changed>(
                "customers",
                "e2",
                [new ProjectionWrite<VersionedRow, string>.UpsertIfNewer("c1", Row("Intermediate", 4), 4)]).ConfigureAwait(false);

            var row = await LoadAsync(path).ConfigureAwait(false);
            row!.Name.Should().Be("Explicit");
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Builds one versioned read-model row for key <c>c1</c>.
    /// </summary>
    /// <param name="name">The display name stored on the row.</param>
    /// <param name="sourceVersion">The monotonic source version stored on the row.</param>
    /// <returns>The row to write.</returns>
    private static VersionedRow Row(string name, long sourceVersion)
    {
        return new VersionedRow { CustomerId = "c1", Name = name, SourceVersion = sourceVersion };
    }

    /// <summary>
    ///     Loads the single stored row from a fresh context.
    /// </summary>
    /// <param name="path">The database file path.</param>
    /// <returns>The stored row, or <see langword="null" /> when absent.</returns>
    private static async Task<VersionedRow?> LoadAsync(string path)
    {
        using var verifier = CreateDbContext(path);
        return await verifier.Rows.FindAsync("c1").ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates a runner over a fresh context per attempt on one database file.
    /// </summary>
    /// <param name="path">The database file path.</param>
    /// <returns>The runner under test.</returns>
    private static EfCoreProjectionTransactionRunner<TestDbContext> CreateRunner(string path)
    {
        return new EfCoreProjectionTransactionRunner<TestDbContext>(
            _ => Task.FromResult(CreateDbContext(path)),
            new EntityFrameworkCoreProjectionStoreOptions());
    }

    /// <summary>
    ///     Creates the database schema on one database file.
    /// </summary>
    /// <param name="path">The database file path.</param>
    /// <returns>A task that completes when the schema exists.</returns>
    private static async Task EnsureSchemaAsync(string path)
    {
        using var dbContext = CreateDbContext(path);
        await dbContext.Database.EnsureCreatedAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates a context over one database file.
    /// </summary>
    /// <param name="path">The database file path.</param>
    /// <returns>The context.</returns>
    private static TestDbContext CreateDbContext(string path)
    {
        var options = new DbContextOptionsBuilder().UseSqlite($"Data Source={path}").Options;
        return new TestDbContext(options);
    }

    /// <summary>
    ///     Creates a unique database file path.
    /// </summary>
    /// <returns>The database file path.</returns>
    private static string CreateDatabasePath()
    {
        return Path.Combine(Path.GetTempPath(), $"litebus-projection-source-version-{Guid.NewGuid():N}.db");
    }

    /// <summary>
    ///     Deletes one database file and its sidecar files.
    /// </summary>
    /// <param name="path">The database file path.</param>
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

    /// <summary>
    ///     The versioned read model every case writes.
    /// </summary>
    private sealed class VersionedRow : IVersionedReadModel
    {
        /// <summary>
        ///     Gets or sets the primary key of the row.
        /// </summary>
        public string CustomerId { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets the display name stored on the row.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets the monotonic source version last applied to the row.
        /// </summary>
        public long SourceVersion { get; set; }
    }

    /// <summary>
    ///     The event type named by the runner calls.
    /// </summary>
    private sealed record Changed(string Key) : IEvent;

    /// <summary>
    ///     The database context mapping the read model and the deduplication markers.
    /// </summary>
    private sealed class TestDbContext : DbContext, IProjectionDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="TestDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public TestDbContext(DbContextOptions options)
            : base(options)
        {
        }

        /// <summary>
        ///     Gets the deduplication marker set.
        /// </summary>
        public DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents => Set<ProjectionProcessedEventEntity>();

        /// <summary>
        ///     Gets the read-model set.
        /// </summary>
        public DbSet<VersionedRow> Rows => Set<VersionedRow>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.AddLiteBusProjectionModel();
            modelBuilder.Entity<VersionedRow>().HasKey(row => row.CustomerId);
        }
    }
}
