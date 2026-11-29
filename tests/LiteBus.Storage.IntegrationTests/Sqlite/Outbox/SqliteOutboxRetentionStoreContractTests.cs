using LiteBus.Outbox.Storage.Sqlite;
using LiteBus.Storage.Testing;
using ContractTests = LiteBus.Storage.Testing.OutboxRetentionStoreContractTests;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Outbox;

/// <summary>
///     Runs the shared outbox retention contracts against <see cref="SqliteOutboxStore" /> with file-backed SQLite.
/// </summary>
public sealed class SqliteOutboxRetentionStoreContractTests : ContractTests, IClassFixture<SqliteOutboxTestFixture>
{
    /// <summary>
    ///     The fixture that owns the isolated database file.
    /// </summary>
    private readonly SqliteOutboxTestFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxRetentionStoreContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The SQLite fixture.</param>
    public SqliteOutboxRetentionStoreContractTests(SqliteOutboxTestFixture fixture)
    {
        _fixture = fixture;
    }

    /// <inheritdoc />
    protected override OutboxStoreContracts CreateStore()
    {
        _fixture.ResetAsync().GetAwaiter().GetResult();

        var store = new SqliteOutboxStore(_fixture.CreateConnectionFactory());
        return new OutboxStoreContracts(store, store, store, store, store);
    }
}
