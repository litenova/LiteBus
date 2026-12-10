using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Storage.Sqlite;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;
using LiteBus.Storage.Testing;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Auditing;

/// <summary>
///     Runs the shared audit chain store contract against a file-backed SQLite database.
/// </summary>
public sealed class SqliteAuditChainStoreContractTests : AuditChainStoreContractTests<SqliteAuditRecord>, IAsyncLifetime, IDisposable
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
    ///     The audit table options used by the store.
    /// </summary>
    private SqliteAuditStoreOptions _options = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _factory = _database.CreateFactory();
        _options = new SqliteAuditStoreOptions();
        await SqliteAuditSchema.EnsureAsync(_factory, _options).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override IStagingAuditChainStore<SqliteAuditRecord> CreateStore()
    {
        var store = new SqliteAuditChainStore<SqliteAuditRecord>(
            new SqliteAuditStoreRegistration(_factory, _options));

        return new StagingAuditChainStore<SqliteAuditRecord>(
            store,
            (segment, document, cancellationToken) => store.StageOutOfBandAsync(segment, document, cancellationToken));
    }

    /// <inheritdoc />
    protected override SqliteAuditRecord CreateDocument(string marker)
    {
        return new SqliteAuditRecord
        {
            Id = Guid.NewGuid(),
            Action = marker,
            Outcome = AuditOutcome.Succeeded,
            OccurredAt = BaseTime
        };
    }

    /// <inheritdoc />
    protected override string GetMarker(SqliteAuditRecord document)
    {
        return document.Action;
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
