using LiteBus.Inbox.Storage.Sqlite;
using LiteBus.Storage.Testing;
using ContractTests = LiteBus.Storage.Testing.InboxRetentionStoreContractTests;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Inbox;

/// <summary>
///     Runs the shared inbox retention contracts against <see cref="SqliteInboxStore" /> with file-backed SQLite.
/// </summary>
public sealed class SqliteInboxRetentionStoreContractTests : ContractTests, IClassFixture<SqliteInboxTestFixture>
{
    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly SqliteInboxTestFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxRetentionStoreContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public SqliteInboxRetentionStoreContractTests(SqliteInboxTestFixture fixture)
    {
        _fixture = fixture;
    }

    /// <inheritdoc />
    protected override InboxRetentionStoreContractRoles CreateStore()
    {
        _fixture.ResetAsync().GetAwaiter().GetResult();

        var store = new SqliteInboxStore(_fixture.CreateConnectionFactory());
        return new InboxRetentionStoreContractRoles(store, store, store, store, store);
    }
}
