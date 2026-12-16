using LiteBus.Outbox.Storage.Sqlite;
using LiteBus.Storage.Testing;
using LiteBus.Testing;
using ContractTests = LiteBus.Storage.Testing.OutboxStoreContractTests;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Outbox;

/// <summary>
///     Runs the shared outbox store contracts against <see cref="SqliteOutboxStore" /> on a WAL file database.
/// </summary>
public sealed class SqliteOutboxStoreContractTests : ContractTests, IClassFixture<SqliteOutboxTestFixture>
{
    /// <summary>
    ///     The fixed instant every explicit-clock test starts its manual clock from.
    /// </summary>
    private static readonly DateTimeOffset ExplicitClockStart = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly SqliteOutboxTestFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxStoreContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public SqliteOutboxStoreContractTests(SqliteOutboxTestFixture fixture)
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
    ///     Verifies that advancing a manual clock past visible-after unlocks a delayed SQLite outbox row.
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
    ///     Verifies that advancing a manual clock past visible-after unlocks a retried SQLite outbox row.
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
    ///     Verifies that advancing a manual clock past a lease expiry reclaims the SQLite outbox row.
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
    ///     Verifies that renewal on the manual clock expires a SQLite outbox lease from that clock.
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
    protected override bool UsesDatabaseClock => true;

    /// <inheritdoc />
    protected override OutboxStoreContracts CreateStore()
    {
        _fixture.ResetAsync().GetAwaiter().GetResult();

        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        return new OutboxStoreContracts(store, store, store, store, store, store, store, store);
    }

    /// <summary>
    ///     Creates an outbox store that reads lease timestamps from the supplied manual clock.
    /// </summary>
    /// <param name="clock">The explicit clock handed to the store.</param>
    /// <returns>The store contracts backed by one explicit-clock store instance.</returns>
    private OutboxStoreContracts CreateExplicitClockStore(ManualTimeProvider clock)
    {
        _fixture.ResetAsync().GetAwaiter().GetResult();

        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory(), timeProvider: clock);
        return new OutboxStoreContracts(store, store, store, store, store, store, store, store);
    }
}
