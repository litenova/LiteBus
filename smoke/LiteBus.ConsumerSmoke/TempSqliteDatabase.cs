using LiteBus.Storage.Sqlite;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Owns one temporary SQLite database file and its connection factory for a scenario, and deletes the file on
///     disposal.
/// </summary>
internal sealed class TempSqliteDatabase : IAsyncDisposable
{
    /// <summary>
    ///     The temporary database file path.
    /// </summary>
    private readonly string _path;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TempSqliteDatabase" /> class.
    /// </summary>
    internal TempSqliteDatabase()
    {
        _path = Path.Combine(Path.GetTempPath(), $"litebus-smoke-{Guid.NewGuid():N}.db");
        Factory = new SqliteConnectionFactory($"Data Source={_path}");
    }

    /// <summary>
    ///     Gets the connection factory over the temporary database file.
    /// </summary>
    internal SqliteConnectionFactory Factory { get; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync().ConfigureAwait(false);

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm", "-journal" })
        {
            try
            {
                File.Delete(_path + suffix);
            }
            catch (IOException)
            {
                // A leftover sidecar file in the temp directory does not fail the smoke.
            }
        }
    }
}
