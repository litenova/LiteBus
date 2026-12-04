using LiteBus.Commands.Recurring;
using LiteBus.Commands.Recurring.Storage.Sqlite;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;
using LiteBus.Storage.Testing;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Recurring;

/// <summary>
///     Runs the shared recurring occurrence store contract against a file-backed SQLite database.
/// </summary>
public sealed class SqliteRecurringOccurrenceStoreContractTests : RecurringOccurrenceStoreContractTests, IAsyncLifetime, IDisposable
{
    /// <summary>
    ///     The temporary database disposed after the test class instance finishes.
    /// </summary>
    private SqliteTestDatabase? _database;

    /// <summary>
    ///     The factory shared by stores created within one contract test.
    /// </summary>
    private SqliteConnectionFactory _factory = null!;

    /// <summary>
    ///     The occurrence table options used by the store.
    /// </summary>
    private SqliteRecurringLeaseOptions _options = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _factory = _database.CreateFactory();
        _options = new SqliteRecurringLeaseOptions();
        await SqliteRecurringOccurrenceSchema.EnsureAsync(_factory, _options).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override IRecurringOccurrenceStore CreateStore()
    {
        return new SqliteRecurringOccurrenceStore(_factory, _options);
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
