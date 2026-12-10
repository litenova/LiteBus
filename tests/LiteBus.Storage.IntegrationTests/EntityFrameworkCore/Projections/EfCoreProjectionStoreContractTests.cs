using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using LiteBus.Storage.Testing;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Projections;

/// <summary>
///     Runs the shared projection store contracts against the Entity Framework Core runner on SQLite.
/// </summary>
public sealed class EfCoreProjectionStoreContractTests : ProjectionStoreContractTests, IAsyncLifetime
{
    /// <summary>
    ///     The database files created for contract cases, deleted after each test.
    /// </summary>
    private readonly List<string> databasePaths = [];

    /// <summary>
    ///     The database file backing the runner created for the current test case.
    /// </summary>
    private string currentPath = string.Empty;

    /// <inheritdoc />
    protected override IProjectionTransactionRunner CreateRunner()
    {
        currentPath = Path.Combine(Path.GetTempPath(), $"litebus-projection-contract-{Guid.NewGuid():N}.db");
        databasePaths.Add(currentPath);

        using (var dbContext = CreateDbContext(currentPath))
        {
            dbContext.Database.EnsureCreated();
        }

        return new EfCoreProjectionTransactionRunner<ContractDbContext>(
            _ => Task.FromResult(CreateDbContext(currentPath)),
            new EntityFrameworkCoreProjectionStoreOptions());
    }

    /// <inheritdoc />
    protected override async Task<ContractReadModel?> LoadAsync(string key)
    {
        using var dbContext = CreateDbContext(currentPath);
        return await dbContext.Rows.FindAsync(key).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task InitializeAsync()
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        foreach (var path in databasePaths)
        {
            string[] candidates = [path, path + "-wal", path + "-shm", path + "-journal"];
            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    File.Delete(candidate);
                }
            }
        }

        databasePaths.Clear();
        return Task.CompletedTask;
    }

    private static ContractDbContext CreateDbContext(string path)
    {
        var options = new DbContextOptionsBuilder().UseSqlite($"Data Source={path}").Options;
        return new ContractDbContext(options);
    }

    /// <summary>
    ///     The SQLite context carrying the contract read model and the processed-event marker table.
    /// </summary>
    private sealed class ContractDbContext : DbContext, IProjectionDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="ContractDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public ContractDbContext(DbContextOptions options)
            : base(options)
        {
        }

        /// <summary>
        ///     Gets the processed-event markers.
        /// </summary>
        public DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents => Set<ProjectionProcessedEventEntity>();

        /// <summary>
        ///     Gets the contract read-model rows.
        /// </summary>
        public DbSet<ContractReadModel> Rows => Set<ContractReadModel>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.AddLiteBusProjectionModel();
            modelBuilder.Entity<ContractReadModel>().HasKey(row => row.Key);
        }
    }
}
