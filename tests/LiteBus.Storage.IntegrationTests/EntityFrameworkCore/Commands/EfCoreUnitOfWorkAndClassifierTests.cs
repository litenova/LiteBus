using System.Data.Common;
using LiteBus.Commands;
using LiteBus.Commands.Storage.EntityFrameworkCore;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Commands;

/// <summary>
///     Verifies the Entity Framework Core command unit of work, idempotency store in-memory fallback, and concurrency
///     refusal classifier.
/// </summary>
public sealed class EfCoreUnitOfWorkAndClassifierTests : IClassFixture<CommandsSqliteWalFixture>
{
    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly CommandsSqliteWalFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreUnitOfWorkAndClassifierTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public EfCoreUnitOfWorkAndClassifierTests(CommandsSqliteWalFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    ///     Confirms a standalone unit of work commits tracked rows when its SQLite transaction succeeds.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task CommitAsync_WithTrackedChanges_ShouldPersistRows()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var context = _fixture.CreateContext();
        await using (context.ConfigureAwait(false))
        {
            var unitOfWork = new EfCoreUnitOfWork<IntegrationIdempotencyDbContext>(context);
            await unitOfWork.BeginAsync().ConfigureAwait(false);
            context.IdempotencyRecords.Add(CreateRecord("uow-commit"));
            await unitOfWork.CommitAsync().ConfigureAwait(false);
        }

        var verification = _fixture.CreateContext();
        await using (verification.ConfigureAwait(false))
        {
            (await verification.IdempotencyRecords
                .AsNoTracking()
                .SingleOrDefaultAsync(record => record.IdempotencyKey == "uow-commit")
                .ConfigureAwait(false)).Should().NotBeNull();
        }
    }

    /// <summary>
    ///     Confirms a standalone unit of work rolls back tracked rows when its SQLite transaction is abandoned.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task RollbackAsync_WithOpenTransaction_ShouldDiscardRows()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var context = _fixture.CreateContext();
        await using (context.ConfigureAwait(false))
        {
            var unitOfWork = new EfCoreUnitOfWork<IntegrationIdempotencyDbContext>(context);
            await unitOfWork.BeginAsync().ConfigureAwait(false);
            context.IdempotencyRecords.Add(CreateRecord("uow-rollback"));
            await unitOfWork.RollbackAsync().ConfigureAwait(false);
            context.ChangeTracker.Entries().Should().BeEmpty();
        }

        var verification = _fixture.CreateContext();
        await using (verification.ConfigureAwait(false))
        {
            (await verification.IdempotencyRecords
                .AsNoTracking()
                .SingleOrDefaultAsync(record => record.IdempotencyKey == "uow-rollback")
                .ConfigureAwait(false)).Should().BeNull();
        }
    }

    /// <summary>
    ///     Confirms the in-memory provider takes the no-transaction path: commit saves and rollback clears the tracker.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task CommitAsync_WithInMemoryProvider_ShouldSaveWithoutTransaction()
    {
        var databaseName = $"litebus-ef-uow-{Guid.NewGuid():N}";
        var context = CreateInMemoryContext(databaseName);
        await using (context.ConfigureAwait(false))
        {
            var unitOfWork = new EfCoreUnitOfWork<IntegrationIdempotencyDbContext>(context);
            await unitOfWork.BeginAsync().ConfigureAwait(false);
            context.Database.CurrentTransaction.Should().BeNull();
            context.IdempotencyRecords.Add(CreateRecord("uow-memory"));
            await unitOfWork.CommitAsync().ConfigureAwait(false);

            context.IdempotencyRecords.Add(CreateRecord("uow-memory-uncommitted"));
            await unitOfWork.RollbackAsync().ConfigureAwait(false);
            context.ChangeTracker.Entries().Should().BeEmpty();
        }

        var verification = CreateInMemoryContext(databaseName);
        await using (verification.ConfigureAwait(false))
        {
            var keys = await verification.IdempotencyRecords
                .AsNoTracking()
                .Select(record => record.IdempotencyKey)
                .ToListAsync()
                .ConfigureAwait(false);
            keys.Should().Equal("uow-memory");
        }
    }

    /// <summary>
    ///     Confirms the module builder extension registers the Entity Framework Core unit of work as the scoped service.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task UseEntityFrameworkCoreUnitOfWork_ShouldRegisterScopedUnitOfWork()
    {
        await _fixture.ResetAsync().ConfigureAwait(false);

        var options = new DbContextOptionsBuilder<IntegrationIdempotencyDbContext>()
            .UseSqlite(_fixture.ConnectionString)
            .ReplaceService<IModelCacheKeyFactory, IntegrationIdempotencyDbContext.ModelCacheKeyFactory>()
            .Options;

        var services = new ServiceCollection();
        services.AddScoped(_ => new IntegrationIdempotencyDbContext(options, CommandsSqliteWalFixture.StoreOptions()));
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ =>
            {
            });

            registry.AddCommands(commands => commands.UseEntityFrameworkCoreUnitOfWork<IntegrationIdempotencyDbContext>());
        });

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        unitOfWork.Should().BeOfType<EfCoreUnitOfWork<IntegrationIdempotencyDbContext>>();

        var context = scope.ServiceProvider.GetRequiredService<IntegrationIdempotencyDbContext>();
        await ((IUnitOfWorkBoundary) unitOfWork).BeginAsync().ConfigureAwait(false);
        context.IdempotencyRecords.Add(CreateRecord("uow-di"));
        await unitOfWork.CommitAsync().ConfigureAwait(false);

        var verification = _fixture.CreateContext();
        await using (verification.ConfigureAwait(false))
        {
            (await verification.IdempotencyRecords
                .AsNoTracking()
                .SingleOrDefaultAsync(record => record.IdempotencyKey == "uow-di")
                .ConfigureAwait(false)).Should().NotBeNull();
        }
    }

    /// <summary>
    ///     Confirms the Entity Framework Core idempotency store round-trips a claim through the in-memory provider.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task TryClaimAsync_WithInMemoryProvider_ShouldGrantThenReplayCompletedPayload()
    {
        var context = CreateInMemoryContext($"litebus-ef-idem-{Guid.NewGuid():N}");
        await using (context.ConfigureAwait(false))
        {
            var store = new EfCoreIdempotencyStore<IntegrationIdempotencyDbContext>(context);
            var key = "idem-memory:" + Guid.NewGuid().ToString("N");

            var claim = await store.TryClaimAsync(key, "fingerprint", CancellationToken.None).ConfigureAwait(false);
            claim.Outcome.Should().Be(IdempotencyClaimOutcome.Granted);
            claim.ClaimToken.Should().NotBeNullOrWhiteSpace();

            var inFlight = await store.TryClaimAsync(key, "fingerprint", CancellationToken.None).ConfigureAwait(false);
            inFlight.Outcome.Should().Be(IdempotencyClaimOutcome.InFlight);

            await store.CompleteAsync(key, claim.ClaimToken!, "payload", CancellationToken.None).ConfigureAwait(false);

            var replay = await store.TryClaimAsync(key, "fingerprint", CancellationToken.None).ConfigureAwait(false);
            replay.Outcome.Should().Be(IdempotencyClaimOutcome.AlreadyCompleted);
            replay.Payload.Should().Be("payload");
        }
    }

    /// <summary>
    ///     Confirms an Entity Framework Core optimistic concurrency exception maps to the conflict refusal code.
    /// </summary>
    [Fact]
    public void TryClassify_WithDbUpdateConcurrencyException_ShouldDenyWithConflictCode()
    {
        var classifier = new EfCoreConcurrencyRefusalClassifier();

        var classified = classifier.TryClassify(
            new DbUpdateConcurrencyException("Another writer changed the row."),
            out var refusal);

        classified.Should().BeTrue();
        refusal.Outcome.Should().Be(MediationOutcome.Denied);
        refusal.IsDenied.Should().BeTrue();
        refusal.Code.Should().Be(ConcurrencyRefusalCodes.Conflict);
        refusal.Code.Should().Be(EfCoreConcurrencyRefusalClassifier.ConcurrencyConflictCode);
    }

    /// <summary>
    ///     Confirms the classifier walks the whole exception graph and finds a database serialization conflict.
    /// </summary>
    [Fact]
    public void TryClassify_WhenAggregateWrapsSerializationFailure_ShouldDenyWithConflictCode()
    {
        var classifier = new EfCoreConcurrencyRefusalClassifier();
        var exception = new AggregateException(
            "batch failed",
            new InvalidOperationException("unrelated"),
            new SqlStateDbException("40001"));

        var classified = classifier.TryClassify(exception, out var refusal);

        classified.Should().BeTrue();
        refusal.Outcome.Should().Be(MediationOutcome.Denied);
        refusal.Code.Should().Be(ConcurrencyRefusalCodes.Conflict);
    }

    /// <summary>
    ///     Confirms an unrelated exception is not classified as a concurrency conflict.
    /// </summary>
    [Fact]
    public void TryClassify_WithUnrelatedException_ShouldReturnFalse()
    {
        var classifier = new EfCoreConcurrencyRefusalClassifier();

        var classified = classifier.TryClassify(new InvalidOperationException("unrelated"), out var refusal);

        classified.Should().BeFalse();
        refusal.Outcome.Should().Be(MediationOutcome.Succeeded);
        refusal.Code.Should().BeNull();
    }

    /// <summary>
    ///     Builds one idempotency record for a unit-of-work test.
    /// </summary>
    /// <param name="key">The idempotency key.</param>
    /// <returns>The new record.</returns>
    private static IdempotencyRecordEntity CreateRecord(string key)
    {
        return new IdempotencyRecordEntity
        {
            IdempotencyKey = key,
            ClaimedAt = DateTimeOffset.UtcNow,
            ClaimToken = Guid.NewGuid().ToString("N")
        };
    }

    /// <summary>
    ///     Creates an in-memory context with an isolated model cache key.
    /// </summary>
    /// <param name="databaseName">The in-memory database name.</param>
    /// <returns>The configured context.</returns>
    private static IntegrationIdempotencyDbContext CreateInMemoryContext(string databaseName)
    {
        var builder = new DbContextOptionsBuilder<IntegrationIdempotencyDbContext>()
            .UseInMemoryDatabase(databaseName)
            .ReplaceService<IModelCacheKeyFactory, IntegrationIdempotencyDbContext.ModelCacheKeyFactory>();

        return new IntegrationIdempotencyDbContext(
            builder.Options,
            new EntityFrameworkCoreIdempotencyStoreOptions
            {
                TableName = "idempotency_ef_memory_tests",
                Provider = EfCoreStorageProvider.InMemory
            },
            EfCoreStorageProvider.InMemory);
    }

    /// <summary>
    ///     A database exception carrying a PostgreSQL serialization failure SQL state.
    /// </summary>
    private sealed class SqlStateDbException : DbException
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="SqlStateDbException" /> class.
        /// </summary>
        /// <param name="sqlState">The SQL state reported by the driver.</param>
        public SqlStateDbException(string sqlState)
        {
            SqlStateValue = sqlState;
        }

        /// <inheritdoc />
        public override string SqlState => SqlStateValue;

        /// <summary>
        ///     Gets the SQL state reported by the driver.
        /// </summary>
        private string SqlStateValue { get; }
    }
}
