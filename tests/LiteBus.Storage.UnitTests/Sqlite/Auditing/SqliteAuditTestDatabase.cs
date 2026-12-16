using LiteBus.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.UnitTests.Sqlite.Auditing;

/// <summary>
///     Provides a unique file-backed SQLite database for auditing storage tests and removes its sidecar files
///     after every test.
/// </summary>
internal sealed class SqliteAuditTestDatabase : IAsyncDisposable, IDisposable
{
    /// <summary>
    ///     Gets the absolute path of the database file.
    /// </summary>
    public string Path { get; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(),
        $"litebus-sqlite-auditing-tests-{Guid.NewGuid():N}.db");

    /// <summary>
    ///     Gets the connection string shared by factories in one test.
    /// </summary>
    public string ConnectionString { get; }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteAuditTestDatabase" /> class.
    /// </summary>
    public SqliteAuditTestDatabase()
    {
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 30,
            Pooling = true
        }.ToString();
    }

    /// <summary>
    ///     Creates a factory that opens separate connections to this database.
    /// </summary>
    /// <param name="pragmaOptions">Optional pragma and retry settings for the factory.</param>
    /// <returns>A factory owned by the caller.</returns>
    public SqliteConnectionFactory CreateFactory(SqlitePragmaOptions? pragmaOptions = null)
    {
        return new SqliteConnectionFactory(ConnectionString, pragmaOptions);
    }

    /// <summary>
    ///     Creates pragma settings with WAL journaling, in-process write gating, and a short busy timeout, so a
    ///     second writer against an ambient transaction write lock fails fast instead of blocking silently.
    /// </summary>
    /// <returns>The pragma settings for a write-gated factory.</returns>
    public static SqlitePragmaOptions CreateWriteGatedPragmas()
    {
        return new SqlitePragmaOptions
        {
            JournalMode = SqliteJournalMode.Wal,
            BusyTimeoutMs = 500,
            EnableInProcessWriteGate = true
        };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        string[] candidates = [Path, $"{Path}-wal", $"{Path}-shm", $"{Path}-journal"];

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                File.Delete(candidate);
            }
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
