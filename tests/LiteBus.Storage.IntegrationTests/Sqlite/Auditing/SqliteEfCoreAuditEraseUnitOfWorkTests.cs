using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore.Sqlite;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Auditing;

/// <summary>
///     Verifies that <see cref="IAuditChain.EraseAsync" /> and <see cref="IAuditChain.ExpireSegmentAsync" /> for the
///     Entity Framework Core audit store run inside an active <see cref="EfCoreSqliteUnitOfWork{TContext}" />
///     transaction without deadlocking on the SQLite writer lock, and that each operation commits or rolls back
///     with that unit of work.
/// </summary>
public sealed class SqliteEfCoreAuditEraseUnitOfWorkTests
{
    /// <summary>
    ///     The timestamp stamped on seeded segment heads and documents.
    /// </summary>
    private static readonly DateTimeOffset OpenedAt = new(2026, 5, 4, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     The bound applied to every unit-of-work operation so a deadlock fails fast instead of hanging the suite.
    /// </summary>
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     Verifies that erasure inside the unit of work commits with the caller transaction.
    /// </summary>
    /// <returns>A task that completes when the commit assertions finish.</returns>
    [Fact]
    public Task EraseAsync_InsideEfCoreSqliteUnitOfWork_ShouldCommitWithTheUnitOfWorkWithoutDeadlock()
    {
        return RunEraseInsideUnitOfWorkAsync(commit: true);
    }

    /// <summary>
    ///     Verifies that erasure inside the unit of work rolls back with the caller transaction.
    /// </summary>
    /// <returns>A task that completes when the rollback assertions finish.</returns>
    [Fact]
    public Task EraseAsync_InsideEfCoreSqliteUnitOfWork_ShouldRollBackWithTheUnitOfWork()
    {
        return RunEraseInsideUnitOfWorkAsync(commit: false);
    }

    /// <summary>
    ///     Verifies that segment expiry inside the unit of work commits with the caller transaction.
    /// </summary>
    /// <returns>A task that completes when the commit assertions finish.</returns>
    [Fact]
    public Task ExpireSegmentAsync_InsideEfCoreSqliteUnitOfWork_ShouldCommitWithTheUnitOfWorkWithoutDeadlock()
    {
        return RunExpireInsideUnitOfWorkAsync(commit: true);
    }

    /// <summary>
    ///     Verifies that segment expiry inside the unit of work rolls back with the caller transaction.
    /// </summary>
    /// <returns>A task that completes when the rollback assertions finish.</returns>
    [Fact]
    public Task ExpireSegmentAsync_InsideEfCoreSqliteUnitOfWork_ShouldRollBackWithTheUnitOfWork()
    {
        return RunExpireInsideUnitOfWorkAsync(commit: false);
    }

    /// <summary>
    ///     Seeds one audit segment, optionally erases it through <see cref="IAuditChain" /> inside an
    ///     <see cref="EfCoreSqliteUnitOfWork{TContext}" /> transaction, and verifies the committed or rolled-back state.
    /// </summary>
    /// <param name="commit">Whether the unit of work commits (<see langword="true" />) or rolls back (<see langword="false" />).</param>
    /// <returns>A task that completes when the scenario assertions finish.</returns>
    private static async Task RunEraseInsideUnitOfWorkAsync(bool commit)
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var connectionString = database.ConnectionString;

            var setupContext = CreateContext(connectionString);
            await using (setupContext.ConfigureAwait(false))
            {
                await setupContext.Database.EnsureCreatedAsync().ConfigureAwait(false);
            }

            var factory = new SqliteConnectionFactory(
                connectionString,
                new SqlitePragmaOptions
                {
                    JournalMode = SqliteJournalMode.Wal,
                    BusyTimeoutMs = 5000,
                    EnableInProcessWriteGate = true
                });
            await using (factory.ConfigureAwait(false))
            {
                var provider = BuildProvider(connectionString);
                await using (provider.ConfigureAwait(false))
                {
                    var store = provider.GetRequiredService<IAuditChainStore<EfCoreAuditRecord>>();
                    var segment = UniqueSegment("erase-uow");
                    var tenant = $"tenant-{Guid.NewGuid():N}";
                    await SeedAsync(store, segment, tenant).ConfigureAwait(false);

                    using (var scope = provider.CreateScope())
                    {
                        var context = scope.ServiceProvider.GetRequiredService<EraseProbeDbContext>();
                        using var unitOfWork = new EfCoreSqliteUnitOfWork<EraseProbeDbContext>(
                            context,
                            factory,
                            scope.ServiceProvider);

                        await unitOfWork.BeginAsync().WaitAsync(OperationTimeout).ConfigureAwait(false);

                        var chain = scope.ServiceProvider.GetRequiredService<IAuditChain>();
                        var erased = await chain
                            .EraseAsync(new AuditSegmentFilter(TenantId: tenant), "workspace erasure test")
                            .WaitAsync(OperationTimeout)
                            .ConfigureAwait(false);

                        erased.Should().Be(1);

                        var headInside = await store
                            .ReadHeadAsync(segment, CancellationToken.None)
                            .AsTask()
                            .WaitAsync(OperationTimeout)
                            .ConfigureAwait(false);
                        headInside.Should().BeNull();

                        if (commit)
                        {
                            await unitOfWork.CommitAsync().WaitAsync(OperationTimeout).ConfigureAwait(false);
                        }
                        else
                        {
                            await unitOfWork.RollbackAsync().WaitAsync(OperationTimeout).ConfigureAwait(false);
                        }
                    }

                    var headAfter = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
                    var documents = await CollectAsync(
                        store.ReadSegmentAsync(segment, 1, null, CancellationToken.None)).ConfigureAwait(false);

                    if (commit)
                    {
                        headAfter.Should().BeNull();
                        documents.Should().BeEmpty();
                    }
                    else
                    {
                        headAfter.Should().NotBeNull();
                        documents.Should().ContainSingle();
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Seeds one audit segment, optionally expires it through <see cref="IAuditChain.ExpireSegmentAsync" /> inside an
    ///     <see cref="EfCoreSqliteUnitOfWork{TContext}" /> transaction, and verifies the committed or rolled-back state.
    /// </summary>
    /// <param name="commit">Whether the unit of work commits (<see langword="true" />) or rolls back (<see langword="false" />).</param>
    /// <returns>A task that completes when the scenario assertions finish.</returns>
    private static async Task RunExpireInsideUnitOfWorkAsync(bool commit)
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var connectionString = database.ConnectionString;

            var setupContext = CreateContext(connectionString);
            await using (setupContext.ConfigureAwait(false))
            {
                await setupContext.Database.EnsureCreatedAsync().ConfigureAwait(false);
            }

            var factory = new SqliteConnectionFactory(
                connectionString,
                new SqlitePragmaOptions
                {
                    JournalMode = SqliteJournalMode.Wal,
                    BusyTimeoutMs = 5000,
                    EnableInProcessWriteGate = true
                });
            await using (factory.ConfigureAwait(false))
            {
                var provider = BuildProvider(connectionString);
                await using (provider.ConfigureAwait(false))
                {
                    var store = provider.GetRequiredService<IAuditChainStore<EfCoreAuditRecord>>();
                    var segment = UniqueSegment("expire-uow");
                    var tenant = $"tenant-{Guid.NewGuid():N}";
                    await SeedAsync(store, segment, tenant).ConfigureAwait(false);

                    var finalCheckpointId = Guid.Empty;
                    using (var scope = provider.CreateScope())
                    {
                        var context = scope.ServiceProvider.GetRequiredService<EraseProbeDbContext>();
                        using var unitOfWork = new EfCoreSqliteUnitOfWork<EraseProbeDbContext>(
                            context,
                            factory,
                            scope.ServiceProvider);

                        await unitOfWork.BeginAsync().WaitAsync(OperationTimeout).ConfigureAwait(false);

                        var chain = scope.ServiceProvider.GetRequiredService<IAuditChain>();
                        var final = await chain
                            .ExpireSegmentAsync(segment, CancellationToken.None)
                            .WaitAsync(OperationTimeout)
                            .ConfigureAwait(false);

                        final.Segment.Should().Be(segment);
                        final.Sequence.Should().Be(1);
                        final.Count.Should().Be(1);
                        final.Kind.Should().Be(AuditCheckpointKind.Final);
                        finalCheckpointId = final.Id;

                        var headInside = await store
                            .ReadHeadAsync(segment, CancellationToken.None)
                            .AsTask()
                            .WaitAsync(OperationTimeout)
                            .ConfigureAwait(false);
                        headInside.Should().NotBeNull();
                        headInside!.Expired.Should().BeTrue();

                        var documentsInside = await CollectAsync(
                                store.ReadSegmentAsync(segment, 1, null, CancellationToken.None))
                            .WaitAsync(OperationTimeout)
                            .ConfigureAwait(false);
                        documentsInside.Should().BeEmpty();

                        var checkpointInside = await store
                            .ReadCheckpointAsync(final.Id, CancellationToken.None)
                            .AsTask()
                            .WaitAsync(OperationTimeout)
                            .ConfigureAwait(false);
                        checkpointInside.Should().NotBeNull();
                        checkpointInside!.Kind.Should().Be(AuditCheckpointKind.Final);

                        if (commit)
                        {
                            await unitOfWork.CommitAsync().WaitAsync(OperationTimeout).ConfigureAwait(false);
                        }
                        else
                        {
                            await unitOfWork.RollbackAsync().WaitAsync(OperationTimeout).ConfigureAwait(false);
                        }
                    }

                    var headAfter = await store.ReadHeadAsync(segment, CancellationToken.None).ConfigureAwait(false);
                    var documents = await CollectAsync(
                        store.ReadSegmentAsync(segment, 1, null, CancellationToken.None)).ConfigureAwait(false);
                    var checkpointAfter = await store
                        .ReadCheckpointAsync(finalCheckpointId, CancellationToken.None)
                        .ConfigureAwait(false);

                    if (commit)
                    {
                        headAfter.Should().NotBeNull();
                        headAfter!.Expired.Should().BeTrue();
                        documents.Should().BeEmpty();
                        checkpointAfter.Should().NotBeNull();
                        checkpointAfter!.Kind.Should().Be(AuditCheckpointKind.Final);
                        checkpointAfter.Segment.Should().Be(segment);
                        checkpointAfter.Sequence.Should().Be(1);
                    }
                    else
                    {
                        headAfter.Should().NotBeNull();
                        headAfter!.Expired.Should().BeFalse();
                        documents.Should().ContainSingle();
                        checkpointAfter.Should().BeNull();
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Builds the service provider with the Entity Framework Core audit store and hash chain over one probe context.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string shared by every context the provider creates.</param>
    /// <returns>The built service provider.</returns>
    private static ServiceProvider BuildProvider(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<EraseProbeDbContext>(options => options.UseSqlite(connectionString));
        services.AddLiteBus(liteBus =>
        {
            liteBus.AddMessaging(_ => { });
            liteBus.AddAuditing(auditing => auditing
                .UseEntityFrameworkCoreStore<EraseProbeDbContext>()
                .UseHashChain(_ => { })
                .ForCommands());
        });

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Creates a probe context over the test database without creating the schema.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string of the test database.</param>
    /// <returns>The probe context.</returns>
    private static EraseProbeDbContext CreateContext(string connectionString)
    {
        return new EraseProbeDbContext(
            new DbContextOptionsBuilder<EraseProbeDbContext>()
                .UseSqlite(connectionString)
                .Options);
    }

    /// <summary>
    ///     Appends one linked document so the segment has a head and a stored record to erase.
    /// </summary>
    /// <param name="store">The audit chain store under test.</param>
    /// <param name="segment">The segment key to seed.</param>
    /// <param name="tenant">The tenant stamped on the head and document.</param>
    /// <returns>A task that completes when the segment is stored.</returns>
    private static async Task SeedAsync(IAuditChainStore<EfCoreAuditRecord> store, string segment, string tenant)
    {
        var expected = InitialHead(segment, tenant);
        var updated = expected with { LastSequence = 1, LastHash = "hash-1", Count = 1, Version = 1 };
        var document = new EfCoreAuditRecord
        {
            Id = Guid.NewGuid(),
            Action = "orders.place-order",
            Outcome = AuditOutcome.Succeeded,
            OccurredAt = OpenedAt,
            Category = "orders",
            TenantId = tenant,
            Segment = segment,
            Sequence = 1,
            Hash = "hash-1",
            HashScheme = "sha256-v2"
        };

        await store.AppendAsync(segment, expected, [document], updated, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates the initial head a first append expects for one segment.
    /// </summary>
    /// <param name="segment">The segment key.</param>
    /// <param name="tenant">The tenant the segment belongs to.</param>
    /// <returns>The initial head at version zero.</returns>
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

    /// <summary>
    ///     Creates a unique segment key for one scenario.
    /// </summary>
    /// <param name="prefix">The readable segment prefix.</param>
    /// <returns>The unique segment key.</returns>
    private static string UniqueSegment(string prefix)
    {
        return $"{prefix}-{Guid.NewGuid():N}";
    }

    /// <summary>
    ///     Drains an async sequence into a list.
    /// </summary>
    /// <typeparam name="T">The item type of the sequence.</typeparam>
    /// <param name="source">The sequence to drain.</param>
    /// <returns>The drained items.</returns>
    private static async Task<List<T>> CollectAsync<T>(IAsyncEnumerable<T> source)
    {
        List<T> items = [];

        await foreach (var item in source.ConfigureAwait(false))
        {
            items.Add(item);
        }

        return items;
    }

    /// <summary>
    ///     Test database context that maps the Entity Framework Core audit tables on SQLite.
    /// </summary>
    private sealed class EraseProbeDbContext : DbContext, IAuditDbContext
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="EraseProbeDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        public EraseProbeDbContext(DbContextOptions<EraseProbeDbContext> options)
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
