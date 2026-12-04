using LiteBus.Inbox.Storage.Sqlite;
using LiteBus.Storage.Testing;
using ContractTests = LiteBus.Storage.Testing.InboxStoreContractTests;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Inbox;

/// <summary>
///     Runs the shared inbox store contracts against <see cref="SqliteInboxStore" /> on a WAL file database.
/// </summary>
public sealed class SqliteInboxStoreContractTests : ContractTests, IClassFixture<SqliteInboxTestFixture>
{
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

    /// <inheritdoc />
    protected override bool UsesDatabaseClock => true;

    /// <inheritdoc />
    protected override InboxStoreContractRoles CreateStore()
    {
        _fixture.ResetAsync().GetAwaiter().GetResult();

        var store = new SqliteInboxStore(_fixture.CreateConnectionFactory());
        return new InboxStoreContractRoles(store, store, store, store, store, store, store, store);
    }
}
