using LiteBus.Outbox.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.Testing;
using LiteBus.Testing;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Outbox;

/// <summary>
///     Runs shared outbox store contracts against Entity Framework Core with file-backed SQLite.
/// </summary>
public sealed class EfCoreOutboxStoreSqliteContractTests : OutboxStoreContractTests, IClassFixture<SqliteDatabaseFixture>
{
    /// <summary>
    ///     The fixed instant every explicit-clock test starts its manual clock from.
    /// </summary>
    private static readonly DateTimeOffset ExplicitClockStart = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly SqliteDatabaseFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EfCoreOutboxStoreSqliteContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public EfCoreOutboxStoreSqliteContractTests(SqliteDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    ///     Verifies that SQLite leasing uses the database clock.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public Task LeasePendingAsync_WhenCallerClockIsSkewed_ShouldUseDatabaseClock()
    {
        return AssertDatabaseClockIgnoresCallerSkewAsync();
    }

    /// <summary>
    ///     Verifies that advancing a manual clock past visible-after unlocks a delayed EF Core SQLite outbox row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public Task LeasePendingAsync_WhenExplicitClockIsSupplied_ShouldUnlockDelayedRowAfterClockAdvances()
    {
        var clock = new ManualTimeProvider(ExplicitClockStart);
        var store = CreateExplicitClockStore(clock);

        return AssertExplicitClockUnlocksDelayedRowAsync(store, clock);
    }

    /// <summary>
    ///     Verifies that advancing a manual clock past visible-after unlocks a retried EF Core SQLite outbox row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public Task LeasePendingAsync_WhenExplicitClockIsSupplied_ShouldUnlockRetryRowAfterClockAdvances()
    {
        var clock = new ManualTimeProvider(ExplicitClockStart);
        var store = CreateExplicitClockStore(clock);

        return AssertExplicitClockUnlocksRetryRowAsync(store, clock);
    }

    /// <summary>
    ///     Verifies that advancing a manual clock past a lease expiry reclaims the EF Core SQLite outbox row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public Task LeasePendingAsync_WhenExplicitClockIsSupplied_ShouldReclaimExpiredLeaseAfterClockAdvances()
    {
        var clock = new ManualTimeProvider(ExplicitClockStart);
        var store = CreateExplicitClockStore(clock);

        return AssertExplicitClockReclaimsExpiredLeaseAsync(store, clock);
    }

    /// <summary>
    ///     Verifies that renewal on the manual clock expires an EF Core SQLite outbox lease from that clock.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public Task RenewLeaseAsync_WhenExplicitClockIsSupplied_ShouldExpireLeaseFromClock()
    {
        var clock = new ManualTimeProvider(ExplicitClockStart);
        var store = CreateExplicitClockStore(clock);

        return AssertExplicitClockRenewalAsync(store, clock);
    }

    /// <inheritdoc />
    protected override OutboxStoreContracts CreateStore()
    {
        EfCoreProviderTestInfrastructure.ResetOutboxTableAsync(EfCoreStorageProvider.Sqlite, _fixture.ConnectionString).GetAwaiter().GetResult();
        var store = new EfCoreOutboxStore(
            _ => Task.FromResult<IOutboxDbContext>(
                EfCoreProviderTestInfrastructure.CreateOutboxContext(EfCoreStorageProvider.Sqlite, _fixture.ConnectionString)),
            EfCoreProviderTestInfrastructure.OutboxStoreOptions(EfCoreStorageProvider.Sqlite));

        return new OutboxStoreContracts(store, store, store, store, store, store, store, store);
    }

    /// <summary>
    ///     Creates an EF Core SQLite outbox store that reads lease timestamps from the supplied manual clock.
    /// </summary>
    /// <param name="clock">The explicit clock handed to the store.</param>
    /// <returns>The store contracts backed by one explicit-clock store instance.</returns>
    private OutboxStoreContracts CreateExplicitClockStore(ManualTimeProvider clock)
    {
        EfCoreProviderTestInfrastructure.ResetOutboxTableAsync(EfCoreStorageProvider.Sqlite, _fixture.ConnectionString).GetAwaiter().GetResult();
        var store = new EfCoreOutboxStore(
            _ => Task.FromResult<IOutboxDbContext>(
                EfCoreProviderTestInfrastructure.CreateOutboxContext(EfCoreStorageProvider.Sqlite, _fixture.ConnectionString)),
            EfCoreProviderTestInfrastructure.OutboxStoreOptions(EfCoreStorageProvider.Sqlite),
            clock);

        return new OutboxStoreContracts(store, store, store, store, store, store, store, store);
    }
}
