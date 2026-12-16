using LiteBus.Inbox.Storage.Sqlite;
using LiteBus.Storage.Testing;
using LiteBus.Testing;
using ContractTests = LiteBus.Storage.Testing.InboxStoreContractTests;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Inbox;

/// <summary>
///     Runs the shared inbox store contracts against <see cref="SqliteInboxStore" /> on a WAL file database.
/// </summary>
public sealed class SqliteInboxStoreContractTests : ContractTests, IClassFixture<SqliteInboxTestFixture>
{
    /// <summary>
    ///     The fixed instant every explicit-clock test starts its manual clock from.
    /// </summary>
    private static readonly DateTimeOffset ExplicitClockStart = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly SqliteInboxTestFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxStoreContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public SqliteInboxStoreContractTests(SqliteInboxTestFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    ///     Verifies that SQLite leasing uses the real clock instead of a skewed caller timestamp.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public Task LeasePendingAsync_WhenCallerClockIsSkewed_ShouldUseDatabaseClock()
    {
        return AssertDatabaseClockIgnoresCallerSkewAsync();
    }

    /// <summary>
    ///     Verifies that advancing a manual clock past visible-after unlocks a delayed SQLite inbox row.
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
    ///     Verifies that advancing a manual clock past visible-after unlocks a retried SQLite inbox row.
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
    ///     Verifies that advancing a manual clock past a lease expiry reclaims the SQLite inbox row.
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
    ///     Verifies that renewal on the manual clock expires a SQLite inbox lease from that clock.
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
    protected override bool UsesDatabaseClock => true;

    /// <inheritdoc />
    protected override InboxStoreContractRoles CreateStore()
    {
        _fixture.ResetAsync().GetAwaiter().GetResult();

        var store = new SqliteInboxStore(_fixture.CreateConnectionFactory());
        return new InboxStoreContractRoles(store, store, store, store, store, store, store, store);
    }

    /// <summary>
    ///     Creates an inbox store that reads lease timestamps from the supplied manual clock.
    /// </summary>
    /// <param name="clock">The explicit clock handed to the store.</param>
    /// <returns>The store roles backed by one explicit-clock store instance.</returns>
    private InboxStoreContractRoles CreateExplicitClockStore(ManualTimeProvider clock)
    {
        _fixture.ResetAsync().GetAwaiter().GetResult();

        var store = new SqliteInboxStore(_fixture.CreateConnectionFactory(), timeProvider: clock);
        return new InboxStoreContractRoles(store, store, store, store, store, store, store, store);
    }
}
