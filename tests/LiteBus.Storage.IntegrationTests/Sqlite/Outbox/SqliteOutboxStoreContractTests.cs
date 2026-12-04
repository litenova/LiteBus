using LiteBus.Outbox.Storage.Sqlite;
using LiteBus.Storage.Testing;
using ContractTests = LiteBus.Storage.Testing.OutboxStoreContractTests;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Outbox;

/// <summary>
///     Runs the shared outbox store contracts against <see cref="SqliteOutboxStore" /> on a WAL file database.
/// </summary>
public sealed class SqliteOutboxStoreContractTests : ContractTests, IClassFixture<SqliteOutboxTestFixture>
{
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

    /// <inheritdoc />
    protected override bool UsesDatabaseClock => true;

    /// <inheritdoc />
    protected override OutboxStoreContracts CreateStore()
    {
        _fixture.ResetAsync().GetAwaiter().GetResult();

        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        return new OutboxStoreContracts(store, store, store, store, store, store, store, store);
    }
}
