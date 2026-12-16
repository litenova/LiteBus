using System;
using System.IO;
using System.Threading.Tasks;
using LiteBus.Commands.Storage.EntityFrameworkCore;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.UnitTests.EntityFrameworkCore.Commands;

/// <summary>
///     Verifies that the portable EF Core claim keeps working inside an ambient transaction: a duplicate key rolls
///     back to a savepoint instead of aborting the transaction around the existing-row lookup.
/// </summary>
/// <remarks>
///     The store routes through the portable relational claim by overriding the provider, while the context runs on
///     SQLite, so the test exercises the unique-violation path without a PostgreSQL container. The assertions prove
///     the claim outcome for a duplicate inside an ambient transaction and that the transaction still commits. On
///     PostgreSQL the same path is what prevents the error from aborting the whole transaction before the lookup.
/// </remarks>
public sealed class EfCoreIdempotencyStoreSavepointTests
{
    /// <summary>
    ///     Verifies that a duplicate claim inside an ambient transaction returns in-flight and leaves the
    ///     transaction able to commit.
    /// </summary>
    /// <returns>A task that completes when the assertions finish.</returns>
    [Fact]
    public async Task Duplicate_claim_inside_an_ambient_transaction_returns_in_flight_and_commits()
    {
        var database = await TestDatabase.CreateAsync().ConfigureAwait(false);
        await using (database.ConfigureAwait(false))
        {
            var granted = await database.Store.TryClaimAsync("key-in-flight", null).ConfigureAwait(false);
            granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);

            var transaction = await database.Context.Database.BeginTransactionAsync().ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var duplicate = await database.Store.TryClaimAsync("key-in-flight", null).ConfigureAwait(false);

                duplicate.Outcome.Should().Be(IdempotencyClaimOutcome.InFlight);

                await transaction.CommitAsync().ConfigureAwait(false);
            }

            var count = await database.Context.IdempotencyRecords
                .CountAsync(record => record.IdempotencyKey == "key-in-flight")
                .ConfigureAwait(false);
            count.Should().Be(1);
        }
    }

    /// <summary>
    ///     Verifies that a claim granted inside an ambient transaction persists when the transaction commits.
    /// </summary>
    /// <returns>A task that completes when the assertions finish.</returns>
    [Fact]
    public async Task Granted_claim_inside_an_ambient_transaction_persists_after_commit()
    {
        var database = await TestDatabase.CreateAsync().ConfigureAwait(false);
        await using (database.ConfigureAwait(false))
        {
            var transaction = await database.Context.Database.BeginTransactionAsync().ConfigureAwait(false);
            string? claimToken;
            await using (transaction.ConfigureAwait(false))
            {
                var granted = await database.Store.TryClaimAsync("key-granted", null).ConfigureAwait(false);

                granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
                Assert.False(string.IsNullOrWhiteSpace(granted.ClaimToken));
                claimToken = granted.ClaimToken;

                await transaction.CommitAsync().ConfigureAwait(false);
            }

            var stored = await database.Context.IdempotencyRecords
                .SingleAsync(record => record.IdempotencyKey == "key-granted")
                .ConfigureAwait(false);
            stored.ClaimToken.Should().Be(claimToken);
        }
    }

    /// <summary>
    ///     Verifies that a completed key read inside an ambient transaction returns its recorded payload.
    /// </summary>
    /// <returns>A task that completes when the assertions finish.</returns>
    [Fact]
    public async Task Completed_claim_inside_an_ambient_transaction_returns_the_recorded_payload()
    {
        var database = await TestDatabase.CreateAsync().ConfigureAwait(false);
        await using (database.ConfigureAwait(false))
        {
            var granted = await database.Store.TryClaimAsync("key-completed", null).ConfigureAwait(false);
            granted.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            await database.Store.CompleteAsync("key-completed", granted.ClaimToken!, "payload-1").ConfigureAwait(false);

            var transaction = await database.Context.Database.BeginTransactionAsync().ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var repeated = await database.Store.TryClaimAsync("key-completed", null).ConfigureAwait(false);

                repeated.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
                repeated.Payload.Should().Be("payload-1");

                await transaction.CommitAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Owns one file-backed SQLite database, its context, and a store routed through the portable claim path.
    /// </summary>
    private sealed class TestDatabase : IAsyncDisposable
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="TestDatabase" /> class.
        /// </summary>
        /// <param name="context">The database context the store claims through.</param>
        /// <param name="store">The store under test.</param>
        /// <param name="path">The path of the temporary database file.</param>
        private TestDatabase(
            SavepointTestDbContext context,
            EfCoreIdempotencyStore<SavepointTestDbContext> store,
            string path)
        {
            Context = context;
            Store = store;
            Path = path;
        }

        /// <summary>
        ///     Gets the database context the store claims through.
        /// </summary>
        public SavepointTestDbContext Context { get; }

        /// <summary>
        ///     Gets the store under test.
        /// </summary>
        public EfCoreIdempotencyStore<SavepointTestDbContext> Store { get; }

        /// <summary>
        ///     Gets the path of the temporary database file.
        /// </summary>
        private string Path { get; }

        /// <summary>
        ///     Creates a database with the idempotency table and a store forced onto the portable relational claim.
        /// </summary>
        /// <returns>The created test database.</returns>
        public static async Task<TestDatabase> CreateAsync()
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"litebus-savepoint-{Guid.NewGuid():N}.db");
            var modelOptions = new EntityFrameworkCoreIdempotencyStoreOptions();
            var contextOptions = new DbContextOptionsBuilder<SavepointTestDbContext>()
                .UseSqlite($"Data Source={path}")
                .Options;
            var context = new SavepointTestDbContext(contextOptions, modelOptions);
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);

            var storeOptions = new EntityFrameworkCoreIdempotencyStoreOptions
            {
                Provider = EfCoreStorageProvider.PostgreSql
            };
            var store = new EfCoreIdempotencyStore<SavepointTestDbContext>(context, storeOptions);

            return new TestDatabase(context, store, path);
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync().ConfigureAwait(false);

            foreach (var candidate in new[] { Path, Path + "-journal", Path + "-wal", Path + "-shm" })
            {
                if (File.Exists(candidate))
                {
                    File.Delete(candidate);
                }
            }
        }
    }

    /// <summary>
    ///     A database context applying the command idempotency model mapping on SQLite.
    /// </summary>
    private sealed class SavepointTestDbContext : DbContext, IIdempotencyDbContext
    {
        /// <summary>
        ///     The store options that control schema and table mapping.
        /// </summary>
        private readonly EntityFrameworkCoreIdempotencyStoreOptions _storeOptions;

        /// <summary>
        ///     Initializes a new instance of the <see cref="SavepointTestDbContext" /> class.
        /// </summary>
        /// <param name="options">The context options.</param>
        /// <param name="storeOptions">The idempotency store options.</param>
        public SavepointTestDbContext(
            DbContextOptions<SavepointTestDbContext> options,
            EntityFrameworkCoreIdempotencyStoreOptions storeOptions)
            : base(options)
        {
            _storeOptions = storeOptions;
        }

        /// <inheritdoc />
        public DbSet<IdempotencyRecordEntity> IdempotencyRecords => Set<IdempotencyRecordEntity>();

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.AddLiteBusIdempotencyModel(_storeOptions, EfCoreStorageProvider.Sqlite);
        }
    }
}
