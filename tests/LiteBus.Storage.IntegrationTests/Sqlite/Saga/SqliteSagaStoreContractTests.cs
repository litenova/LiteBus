using LiteBus.Messaging.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.Sqlite;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;
using LiteBus.Storage.Testing;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Saga;

/// <summary>
///     Runs the shared saga store contract against a file-backed SQLite database.
/// </summary>
public sealed class SqliteSagaStoreContractTests : SagaStoreContractTests, IAsyncLifetime, IDisposable
{
    /// <summary>
    ///     The serializer used to round-trip the contract's saga state.
    /// </summary>
    private readonly IMessageSerializer _serializer = new SystemTextJsonMessageSerializer();

    /// <summary>
    ///     The temporary database disposed after the test class instance finishes.
    /// </summary>
    private SqliteTestDatabase? _database;

    /// <summary>
    ///     The factory shared by stores created within one contract test.
    /// </summary>
    private SqliteConnectionFactory _factory = null!;

    /// <summary>
    ///     The saga table options used by the store.
    /// </summary>
    private SqliteSagaStoreOptions _options = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _factory = _database.CreateFactory();
        _options = new SqliteSagaStoreOptions();
        await SqliteSagaSchema.EnsureAsync(_factory, _options).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override ISagaStore CreateStore()
    {
        return new SqliteSagaStore(_factory, _serializer, _options);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _factory?.Dispose();
        _factory = null!;
        _database?.Dispose();
        _database = null;
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync().ConfigureAwait(false);
            _factory = null!;
        }

        if (_database is not null)
        {
            await _database.DisposeAsync().ConfigureAwait(false);
            _database = null;
        }
    }
}
