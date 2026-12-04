using System;
using System.IO;
using System.Threading.Tasks;
using LiteBus.Outbox.Storage.Sqlite;
using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Outbox;

/// <summary>
///     Owns the file-backed SQLite database used by one outbox integration test class.
/// </summary>
public sealed class SqliteOutboxTestFixture : IAsyncLifetime
{
    /// <summary>
    ///     The database file deleted when the fixture is reset or disposed.
    /// </summary>
    private string _databasePath = string.Empty;

    /// <summary>
    ///     Gets the connection string that points at this fixture's database file.
    /// </summary>
    public string ConnectionString { get; private set; } = string.Empty;

    /// <inheritdoc />
    public Task InitializeAsync()
    {
        _databasePath = Path.Combine(Path.GetTempPath(), $"litebus-sqlite-outbox-{Guid.NewGuid():N}.db");
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 30,
            Pooling = false
        }.ToString();

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DisposeAsync()
    {
        DeleteDatabaseFiles();
        return Task.CompletedTask;
    }

    /// <summary>
    ///     Creates an independent connection factory configured for WAL journaling.
    /// </summary>
    /// <returns>A factory that opens its own connections to the fixture database.</returns>
    public SqliteConnectionFactory CreateConnectionFactory()
    {
        return new SqliteConnectionFactory(ConnectionString, new SqlitePragmaOptions
        {
            JournalMode = SqliteJournalMode.Wal,
            SynchronousMode = SqliteSynchronousMode.Normal,
            BusyTimeoutMs = 15_000,
            EnableInProcessWriteGate = true
        });
    }

    /// <summary>
    ///     Deletes the previous database file and creates a fresh outbox schema.
    /// </summary>
    /// <returns>A task that completes when the schema exists.</returns>
    public async Task ResetAsync()
    {
        DeleteDatabaseFiles();

        var factory = CreateConnectionFactory();
        await using var configuredFactory = factory.ConfigureAwait(false);
        await SqliteOutboxSchema.EnsureAsync(factory).ConfigureAwait(false);
    }

    /// <summary>
    ///     Deletes the database file together with its WAL and shared-memory sidecars.
    /// </summary>
    private void DeleteDatabaseFiles()
    {
        SqliteConnection.ClearAllPools();

        string[] paths = [_databasePath, $"{_databasePath}-wal", $"{_databasePath}-shm"];
        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
