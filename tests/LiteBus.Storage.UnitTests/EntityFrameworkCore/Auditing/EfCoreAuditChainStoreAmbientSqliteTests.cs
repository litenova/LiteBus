using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.EntityFrameworkCore;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Auditing;

/// <summary>
///     Tests that the EF Core audit chain store enlists short contexts on a matching ambient SQLite
///     transaction, so erasure and expiry inside a caller transaction neither deadlock nor escape it, and
///     that in-band staging writes no placeholder head while tenant erasure still reaches staged-only
///     segments.
/// </summary>
public sealed class EfCoreAuditChainStoreAmbientSqliteTests : IDisposable
{
    private static readonly DateTimeOffset OpenedAt = new(2026, 5, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly string _connectionString;
    private readonly string _databasePath;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreAuditChainStoreAmbientSqliteTests" /> class.
    /// </summary>
    public EfCoreAuditChainStoreAmbientSqliteTests()
    {
        _databasePath = Path.Combine(Path.GetTempPath(), $"litebus-audit-ambient-{Guid.NewGuid():N}.db");
        _connectionString = $"Data Source={_databasePath}";
    }

    [Fact]
    public async Task EraseAsync_inside_an_ambient_transaction_commits_with_the_caller()
    {
        var store = CreateStore();
        var segment = UniqueSegment("erase-commit");
        await SeedSegmentAsync(store, segment).ConfigureAwait(false);

        var (connection, transaction, scope) = await BeginAmbientAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            try
            {
                await store.EraseAsync(new AuditSegmentFilter(), CancellationToken.None).ConfigureAwait(false);

                var headInside = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
                headInside.Should().BeNull();

                await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                scope.Dispose();
            }
        }

        var head = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
        head.Should().BeNull();

        var documents = await CollectAsync(store.ReadSegmentAsync(segment, 1, null, CancellationToken.None)).ConfigureAwait(false);
        documents.Should().BeEmpty();
    }

    [Fact]
    public async Task EraseAsync_inside_an_ambient_transaction_rolls_back_with_the_caller()
    {
        var store = CreateStore();
        var segment = UniqueSegment("erase-rollback");
        await SeedSegmentAsync(store, segment).ConfigureAwait(false);

        var (connection, transaction, scope) = await BeginAmbientAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            try
            {
                await store.EraseAsync(new AuditSegmentFilter(), CancellationToken.None).ConfigureAwait(false);

                var headInside = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
                headInside.Should().BeNull();

                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                scope.Dispose();
            }
        }

        var head = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
        head.Should().NotBeNull();

        var documents = await CollectAsync(store.ReadSegmentAsync(segment, 1, null, CancellationToken.None)).ConfigureAwait(false);
        documents.Should().ContainSingle();
    }

    [Fact]
    public async Task ExpireAsync_inside_an_ambient_transaction_rolls_back_with_the_caller()
    {
        var store = CreateStore();
        var segment = UniqueSegment("expire-rollback");
        await SeedSegmentAsync(store, segment).ConfigureAwait(false);

        var (connection, transaction, scope) = await BeginAmbientAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            try
            {
                await store.ExpireAsync(segment, CancellationToken.None).ConfigureAwait(false);
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                scope.Dispose();
            }
        }

        var head = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
        head.Should().NotBeNull();
        head!.Expired.Should().BeFalse();

        var documents = await CollectAsync(store.ReadSegmentAsync(segment, 1, null, CancellationToken.None)).ConfigureAwait(false);
        documents.Should().ContainSingle();
    }

    [Fact]
    public async Task StageAsync_writes_no_head_and_tenant_erasure_removes_staged_only_segments()
    {
        var store = CreateStore();
        var erasedSegment = UniqueSegment("erased-staged-only");
        var keptSegment = UniqueSegment("kept-staged-only");

        await using (var business = CreateContext())
        {
            var erased = UnlinkedDocument("tenant-a");
            var kept = UnlinkedDocument("tenant-b");

            await store.StageAsync(business, erasedSegment, erased, CancellationToken.None).ConfigureAwait(false);
            await store.StageAsync(business, keptSegment, kept, CancellationToken.None).ConfigureAwait(false);
            await business.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }

        var stagedHead = await store.ReadHeadAsync(erasedSegment, CancellationToken.None).ConfigureAwait(false);
        stagedHead.Should().BeNull();

        await store.EraseAsync(new AuditSegmentFilter(TenantId: "tenant-a"), CancellationToken.None).ConfigureAwait(false);

        var erasedUnlinked = await CollectAsync(store.ListUnlinkedAsync(erasedSegment, null, CancellationToken.None)).ConfigureAwait(false);
        erasedUnlinked.Should().BeEmpty();

        var keptUnlinked = await CollectAsync(store.ListUnlinkedAsync(keptSegment, null, CancellationToken.None)).ConfigureAwait(false);
        keptUnlinked.Should().ContainSingle();

        var keptHead = await store.ReadHeadAsync(keptSegment, CancellationToken.None).ConfigureAwait(false);
        keptHead.Should().BeNull();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            if (File.Exists(_databasePath))
            {
                File.Delete(_databasePath);
            }
        }
        catch (IOException)
        {
            // A pooled SQLite connection may still hold the file briefly; the temp directory reclaims it.
        }
    }

    private static string UniqueSegment(string prefix)
    {
        return $"{prefix}-{Guid.NewGuid():N}";
    }

    private static AuditSegmentHead InitialHead(string segment, string tenant)
    {
        var info = new AuditSegmentInfo(
            segment,
            tenant,
            new Dictionary<string, string>
            {
                ["category"] = "orders",
                ["year"] = "2026"
            },
            OpenedAt);

        return new AuditSegmentHead(info, 0, null, 0, null, null, false, 0);
    }

    private static EfCoreAuditRecord UnlinkedDocument(string tenantId)
    {
        return new EfCoreAuditRecord
        {
            Id = Guid.NewGuid(),
            Action = "orders.place-order",
            Outcome = AuditOutcome.Succeeded,
            OccurredAt = OpenedAt,
            Category = "orders",
            TenantId = tenantId
        };
    }

    private static async Task<List<T>> CollectAsync<T>(IAsyncEnumerable<T> source)
    {
        List<T> items = [];

        await foreach (var item in source.ConfigureAwait(false))
        {
            items.Add(item);
        }

        return items;
    }

    private EfCoreAuditChainStore<EfCoreAuditRecord> CreateStore()
    {
        using (var init = CreateContext())
        {
            init.Database.EnsureCreated();
        }

        return new EfCoreAuditChainStore<EfCoreAuditRecord>(new AuditTestContextFactory(_connectionString));
    }

    private AuditTestDbContext CreateContext()
    {
        var context = new AuditTestDbContext(
            new DbContextOptionsBuilder<AuditTestDbContext>()
                .UseSqlite(_connectionString)
                .Options);
        context.Database.EnsureCreated();

        return context;
    }

    private static async Task SeedSegmentAsync(EfCoreAuditChainStore<EfCoreAuditRecord> store, string segment)
    {
        var expected = InitialHead(segment, "tenant-a");
        var updated = expected with { LastSequence = 1, LastHash = "hash-1", Count = 1, Version = 1 };
        var document = UnlinkedDocument("tenant-a");
        document.Segment = segment;
        document.Sequence = 1;
        document.Hash = "hash-1";
        document.HashScheme = "sha256-v2";

        await store.AppendAsync(segment, expected, [document], updated, CancellationToken.None).ConfigureAwait(false);
    }

    private Task<(SqliteConnection Connection, SqliteTransaction Transaction, SqliteAmbientTransactionScope Scope)>
        BeginAmbientAsync()
    {
        SqliteAmbientTransaction.EnsureFlowSlot();
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        var transaction = connection.BeginTransaction(deferred: false);
        var scope = SqliteAmbientTransaction.Push(connection, transaction);

        return Task.FromResult((connection, transaction, scope));
    }

    /// <summary>
    ///     Opens a fresh audit test context on the test database for each store operation.
    /// </summary>
    private sealed class AuditTestContextFactory : IAuditDbContextFactory
    {
        /// <summary>
        ///     The connection string of the test database.
        /// </summary>
        private readonly string _connectionString;

        /// <summary>
        ///     Initializes a new instance of the <see cref="AuditTestContextFactory" /> class.
        /// </summary>
        /// <param name="connectionString">The connection string of the test database.</param>
        public AuditTestContextFactory(string connectionString)
        {
            _connectionString = connectionString;
        }

        /// <inheritdoc />
        public IAuditDbContext CreateDbContext()
        {
            return new AuditTestDbContext(
                new DbContextOptionsBuilder<AuditTestDbContext>()
                    .UseSqlite(_connectionString)
                    .Options);
        }
    }

    /// <summary>
    ///     Test database context that applies the audit model configuration for the SQLite provider.
    /// </summary>
    private sealed class AuditTestDbContext : DbContext, IAuditDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="AuditTestDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public AuditTestDbContext(DbContextOptions<AuditTestDbContext> options)
            : base(options)
        {
        }

        /// <inheritdoc />
        public DbSet<AuditSegmentHeadEntity> AuditSegmentHeads => Set<AuditSegmentHeadEntity>();

        /// <inheritdoc />
        public DbSet<AuditCheckpointEntity> AuditCheckpoints => Set<AuditCheckpointEntity>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.GetModelBuilderConfiguration(new EntityFrameworkCoreAuditStoreOptions(), EfCoreStorageProvider.Sqlite);
        }
    }
}
