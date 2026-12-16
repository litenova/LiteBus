using LiteBus.Inbox.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using LiteBus.Storage.Testing;
using LiteBus.Testing;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Inbox;

/// <summary>
///     Runs shared inbox store contracts against Entity Framework Core with file-backed SQLite.
/// </summary>
public sealed class EfCoreInboxStoreSqliteContractTests : InboxStoreContractTests, IClassFixture<SqliteDatabaseFixture>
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
    ///     Initializes a new instance of the <see cref="EfCoreInboxStoreSqliteContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public EfCoreInboxStoreSqliteContractTests(SqliteDatabaseFixture fixture)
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
    ///     Verifies that advancing a manual clock past visible-after unlocks a delayed EF Core SQLite inbox row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public Task LeasePendingAsync_WhenExplicitClockIsSupplied_ShouldUnlockDelayedRowAfterClockAdvances()
    {
        var clock = new ManualTimeProvider(ExplicitClockStart);
        var roles = CreateExplicitClockStore(clock);

        return AssertExplicitClockUnlocksDelayedRowAsync(roles, clock);
    }

    /// <summary>
    ///     Verifies that advancing a manual clock past visible-after unlocks a retried EF Core SQLite inbox row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public Task LeasePendingAsync_WhenExplicitClockIsSupplied_ShouldUnlockRetryRowAfterClockAdvances()
    {
        var clock = new ManualTimeProvider(ExplicitClockStart);
        var roles = CreateExplicitClockStore(clock);

        return AssertExplicitClockUnlocksRetryRowAsync(roles, clock);
    }

    /// <summary>
    ///     Verifies that advancing a manual clock past a lease expiry reclaims the EF Core SQLite inbox row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public Task LeasePendingAsync_WhenExplicitClockIsSupplied_ShouldReclaimExpiredLeaseAfterClockAdvances()
    {
        var clock = new ManualTimeProvider(ExplicitClockStart);
        var roles = CreateExplicitClockStore(clock);

        return AssertExplicitClockReclaimsExpiredLeaseAsync(roles, clock);
    }

    /// <summary>
    ///     Verifies that renewal on the manual clock expires an EF Core SQLite inbox lease from that clock.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public Task RenewLeaseAsync_WhenExplicitClockIsSupplied_ShouldExpireLeaseFromClock()
    {
        var clock = new ManualTimeProvider(ExplicitClockStart);
        var roles = CreateExplicitClockStore(clock);

        return AssertExplicitClockRenewalAsync(roles, clock);
    }

    /// <inheritdoc />
    protected override InboxStoreContractRoles CreateStore()
    {
        EfCoreProviderTestInfrastructure.ResetInboxTableAsync(EfCoreStorageProvider.Sqlite, _fixture.ConnectionString).GetAwaiter().GetResult();
        var store = new EfCoreInboxStore(
            _ => Task.FromResult<IInboxDbContext>(
                EfCoreProviderTestInfrastructure.CreateInboxContext(EfCoreStorageProvider.Sqlite, _fixture.ConnectionString)),
            EfCoreProviderTestInfrastructure.InboxStoreOptions(EfCoreStorageProvider.Sqlite));

        return new InboxStoreContractRoles(store, store, store, store, store, store, store, store);
    }

    /// <summary>
    ///     Creates an EF Core SQLite inbox store that reads lease timestamps from the supplied manual clock.
    /// </summary>
    /// <param name="clock">The explicit clock handed to the store.</param>
    /// <returns>The store roles backed by one explicit-clock store instance.</returns>
    private InboxStoreContractRoles CreateExplicitClockStore(ManualTimeProvider clock)
    {
        EfCoreProviderTestInfrastructure.ResetInboxTableAsync(EfCoreStorageProvider.Sqlite, _fixture.ConnectionString).GetAwaiter().GetResult();
        var store = new EfCoreInboxStore(
            _ => Task.FromResult<IInboxDbContext>(
                EfCoreProviderTestInfrastructure.CreateInboxContext(EfCoreStorageProvider.Sqlite, _fixture.ConnectionString)),
            EfCoreProviderTestInfrastructure.InboxStoreOptions(EfCoreStorageProvider.Sqlite),
            clock);

        return new InboxStoreContractRoles(store, store, store, store, store, store, store, store);
    }
}
