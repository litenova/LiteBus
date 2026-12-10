using System.Data.Common;
using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies the Entity Framework Core stateful applier loads every requested key with one query.
/// </summary>
public sealed class EfCoreProjectionBatchLoadTests
{
    /// <summary>
    ///     Confirms one event touching five rows issues one read-model select and stages every row.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenFiveKeysRequested_ShouldLoadKeysOnce()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var counter = new ReadModelSelectCounter();
            var runner = CreateRunner(path, counter);
            var projection = new BatchTotalProjection();

            await runner.RunStatefulAsync<BatchTotalRow, string, BatchPlacedEvent>(
                "batch-totals",
                "event-1",
                projection,
                new BatchPlacedEvent(["order-1", "order-2", "order-3", "order-4", "order-5"], 10)).ConfigureAwait(false);

            counter.ReadModelSelects.Should().Be(1);
            using var verifier = CreateDbContext(path);
            (await verifier.BatchTotals.CountAsync().ConfigureAwait(false)).Should().Be(5);
            var row = await verifier.BatchTotals.FindAsync("order-3").ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Total.Should().Be(10);
            (await verifier.ProjectionProcessedEvents.CountAsync().ConfigureAwait(false)).Should().Be(1);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a key list larger than one batch loads in chunks of 500 keys and stages every row.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenKeysExceedOneBatch_ShouldLoadInChunksAndStageEveryRow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var counter = new ReadModelSelectCounter();
            var runner = CreateRunner(path, counter);
            var keys = Enumerable.Range(0, 501).Select(index => $"order-{index}").ToArray();

            await runner.RunStatefulAsync<BatchTotalRow, string, BatchPlacedEvent>(
                "batch-totals",
                "event-1",
                new BatchTotalProjection(),
                new BatchPlacedEvent(keys, 10)).ConfigureAwait(false);

            counter.ReadModelSelects.Should().Be(2);
            using var verifier = CreateDbContext(path);
            (await verifier.BatchTotals.CountAsync().ConfigureAwait(false)).Should().Be(501);
            var last = await verifier.BatchTotals.FindAsync("order-500").ConfigureAwait(false);
            last.Should().NotBeNull();
            last!.Total.Should().Be(10);
            (await verifier.ProjectionProcessedEvents.CountAsync().ConfigureAwait(false)).Should().Be(1);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms an event with no keys claims the event without querying read models.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenNoKeysRequested_ShouldClaimWithoutRowQuery()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var counter = new ReadModelSelectCounter();
            var runner = CreateRunner(path, counter);

            await runner.RunStatefulAsync<BatchTotalRow, string, BatchPlacedEvent>(
                "batch-totals",
                "event-1",
                new BatchTotalProjection(),
                new BatchPlacedEvent([], 10)).ConfigureAwait(false);

            counter.ReadModelSelects.Should().Be(0);
            using var verifier = CreateDbContext(path);
            (await verifier.BatchTotals.CountAsync().ConfigureAwait(false)).Should().Be(0);
            (await verifier.ProjectionProcessedEvents.CountAsync().ConfigureAwait(false)).Should().Be(1);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a projection returning no key list fails before touching the database.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenKeysAreNull_ShouldThrow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path, new ReadModelSelectCounter());

            var act = () => runner.RunStatefulAsync<BatchTotalRow, string, BatchPlacedEvent>(
                "batch-totals",
                "event-1",
                new NullKeysProjection(),
                new BatchPlacedEvent(["order-1"], 10));

            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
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

    private static DbContextOptions CreateOptions(string path, ReadModelSelectCounter? counter = null)
    {
        var builder = new DbContextOptionsBuilder().UseSqlite($"Data Source={path}");

        if (counter is not null)
        {
            builder.AddInterceptors(counter);
        }

        return builder.Options;
    }

    private static BatchDbContext CreateDbContext(string path)
    {
        return new BatchDbContext(CreateOptions(path));
    }

    private static EfCoreProjectionTransactionRunner<BatchDbContext> CreateRunner(string path, ReadModelSelectCounter counter)
    {
        return new EfCoreProjectionTransactionRunner<BatchDbContext>(
            _ => Task.FromResult(new BatchDbContext(CreateOptions(path, counter))),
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

    private sealed class ReadModelSelectCounter : DbCommandInterceptor
    {
        public int ReadModelSelects { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("BatchTotals", StringComparison.OrdinalIgnoreCase)
                && command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                ReadModelSelects++;
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class BatchTotalRow
    {
        public string OrderId { get; set; } = string.Empty;

        public long Total { get; set; }
    }

    private sealed record BatchPlacedEvent(IReadOnlyList<string> OrderIds, long Total) : IEvent;

    private sealed class BatchTotalProjection : IStatefulProjection<BatchTotalRow, string, BatchPlacedEvent>
    {
        public IReadOnlyList<string> KeysFor(BatchPlacedEvent message)
        {
            return message.OrderIds;
        }

        public BatchTotalRow? Apply(string key, BatchTotalRow? current, BatchPlacedEvent message)
        {
            return new BatchTotalRow
            {
                OrderId = key,
                Total = (current?.Total ?? 0) + message.Total,
            };
        }
    }

    private sealed class NullKeysProjection : IStatefulProjection<BatchTotalRow, string, BatchPlacedEvent>
    {
        public IReadOnlyList<string> KeysFor(BatchPlacedEvent message)
        {
            return null!;
        }

        public BatchTotalRow? Apply(string key, BatchTotalRow? current, BatchPlacedEvent message)
        {
            return current;
        }
    }

    private sealed class BatchDbContext : DbContext, IProjectionDbContext
    {
        public BatchDbContext(DbContextOptions options)
            : base(options)
        {
        }

        public DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents => Set<ProjectionProcessedEventEntity>();

        public DbSet<BatchTotalRow> BatchTotals => Set<BatchTotalRow>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.AddLiteBusProjectionModel();
            modelBuilder.Entity<BatchTotalRow>().HasKey(model => model.OrderId);
        }
    }
}
