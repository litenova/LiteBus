using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests;

/// <summary>
///     Verifies the Entity Framework Core projection runner resolves composite keys through member extraction,
///     registered accessors, and explicit component lists.
/// </summary>
public sealed class EfCoreProjectionCompositeKeyTests
{
    /// <summary>
    ///     Confirms a stateless upsert keyed by a composite record round-trips through the database.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenCompositeKeyUpserts_ShouldRoundTrip()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            IReadOnlyList<ProjectionWrite<OrderLineRow, OrderLineKey>> writes =
            [
                new ProjectionWrite<OrderLineRow, OrderLineKey>.Upsert(
                    new OrderLineKey("order-1", 1),
                    new OrderLineRow { OrderId = "order-1", LineNumber = 1, Quantity = 4 }),
            ];

            await runner.RunStatelessAsync<OrderLineRow, OrderLineKey, OrderLineAddedEvent>("order-lines", "event-1", writes).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.OrderLines.FindAsync("order-1", 1).ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Quantity.Should().Be(4);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a stateful projection accumulates each composite-keyed row independently.
    /// </summary>
    [Fact]
    public async Task RunStatefulAsync_WhenCompositeKeysAccumulate_ShouldUpdateEachRow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);
            var projection = new OrderLineProjection();

            await runner.RunStatefulAsync<OrderLineRow, OrderLineKey, OrderLineAddedEvent>(
                "order-lines", "event-1", projection, new OrderLineAddedEvent([new OrderLineKey("order-1", 1), new OrderLineKey("order-1", 2)], 3)).ConfigureAwait(false);
            await runner.RunStatefulAsync<OrderLineRow, OrderLineKey, OrderLineAddedEvent>(
                "order-lines", "event-2", projection, new OrderLineAddedEvent([new OrderLineKey("order-1", 1)], 5)).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var first = await verifier.OrderLines.FindAsync("order-1", 1).ConfigureAwait(false);
            first.Should().NotBeNull();
            first!.Quantity.Should().Be(8);
            var second = await verifier.OrderLines.FindAsync("order-1", 2).ConfigureAwait(false);
            second.Should().NotBeNull();
            second!.Quantity.Should().Be(3);
            (await verifier.ProjectionProcessedEvents.CountAsync().ConfigureAwait(false)).Should().Be(2);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms a key whose shape matches no primary-key component names the key accessor contract in its failure.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenKeyShapeIsUnmapped_ShouldNameKeyAccessor()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            IReadOnlyList<ProjectionWrite<OrderLineRow, UnmappedKey>> writes =
            [
                new ProjectionWrite<OrderLineRow, UnmappedKey>.Upsert(
                    new UnmappedKey("order-1"),
                    new OrderLineRow { OrderId = "order-1", LineNumber = 1, Quantity = 4 }),
            ];

            var act = () => runner.RunStatelessAsync<OrderLineRow, UnmappedKey, OrderLineAddedEvent>("order-lines", "event-1", writes);

            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*IProjectionKeyAccessor*").ConfigureAwait(false);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms an explicit component list round-trips without member extraction.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenObjectArrayKeyMatchesComponents_ShouldRoundTrip()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            object[] key = ["order-1", 1];
            IReadOnlyList<ProjectionWrite<OrderLineRow, object[]>> writes =
            [
                new ProjectionWrite<OrderLineRow, object[]>.Upsert(
                    key,
                    new OrderLineRow { OrderId = "order-1", LineNumber = 1, Quantity = 4 }),
            ];

            await runner.RunStatelessAsync<OrderLineRow, object[], OrderLineAddedEvent>("order-lines", "event-1", writes).ConfigureAwait(false);

            using var verifier = CreateDbContext(path);
            var row = await verifier.OrderLines.FindAsync("order-1", 1).ConfigureAwait(false);
            row.Should().NotBeNull();
            row!.Quantity.Should().Be(4);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    /// <summary>
    ///     Confirms an explicit component list with the wrong length fails with the expected counts.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenObjectArrayKeyMissesComponents_ShouldThrow()
    {
        var path = CreateDatabasePath();
        try
        {
            await EnsureSchemaAsync(path).ConfigureAwait(false);
            var runner = CreateRunner(path);

            object[] key = ["order-1"];
            IReadOnlyList<ProjectionWrite<OrderLineRow, object[]>> writes =
            [
                new ProjectionWrite<OrderLineRow, object[]>.Upsert(
                    key,
                    new OrderLineRow { OrderId = "order-1", LineNumber = 1, Quantity = 4 }),
            ];

            var act = () => runner.RunStatelessAsync<OrderLineRow, object[], OrderLineAddedEvent>("order-lines", "event-1", writes);

            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*carries 1*").ConfigureAwait(false);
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

    private static OrderLineDbContext CreateDbContext(string path)
    {
        return new OrderLineDbContext(CreateOptions(path));
    }

    private static EfCoreProjectionTransactionRunner<OrderLineDbContext> CreateRunner(string path)
    {
        return new EfCoreProjectionTransactionRunner<OrderLineDbContext>(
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

    private sealed class OrderLineRow
    {
        public string OrderId { get; set; } = string.Empty;

        public int LineNumber { get; set; }

        public int Quantity { get; set; }
    }

    private sealed record OrderLineKey(string OrderId, int LineNumber);

    private sealed record UnmappedKey(string Nope);

    private sealed record OrderLineAddedEvent(IReadOnlyList<OrderLineKey> Lines, int Quantity) : IEvent;

    private sealed class OrderLineProjection : IStatefulProjection<OrderLineRow, OrderLineKey, OrderLineAddedEvent>
    {
        public IReadOnlyList<OrderLineKey> KeysFor(OrderLineAddedEvent message)
        {
            return message.Lines;
        }

        public OrderLineRow? Apply(OrderLineKey key, OrderLineRow? current, OrderLineAddedEvent message)
        {
            return new OrderLineRow
            {
                OrderId = key.OrderId,
                LineNumber = key.LineNumber,
                Quantity = (current?.Quantity ?? 0) + message.Quantity,
            };
        }
    }

    private sealed class OrderLineDbContext : DbContext, IProjectionDbContext
    {
        public OrderLineDbContext(DbContextOptions options)
            : base(options)
        {
        }

        public DbSet<ProjectionProcessedEventEntity> ProjectionProcessedEvents => Set<ProjectionProcessedEventEntity>();

        public DbSet<OrderLineRow> OrderLines => Set<OrderLineRow>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.AddLiteBusProjectionModel();
            modelBuilder.Entity<OrderLineRow>().HasKey(model => new { model.OrderId, model.LineNumber });
        }
    }
}
